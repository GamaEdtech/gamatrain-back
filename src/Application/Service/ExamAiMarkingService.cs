namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Security;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.Exam;
    using GamaEdtech.Data.Dto.Provider.Ai;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <inheritdoc cref="IExamAiMarkingService"/>
    public sealed class ExamAiMarkingService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<IStringLocalizer<ExamAiMarkingService>> localizer, Lazy<ILogger<ExamAiMarkingService>> logger,
        Lazy<IAiService> aiService, Lazy<ISubscriptionQuotaService> subscriptionQuotaService, Lazy<IJobScheduler> jobScheduler,
        Lazy<IConfiguration> configuration, Lazy<IApplicationSettingsService> applicationSettingsService)
        : LocalizableServiceBase<ExamAiMarkingService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IExamAiMarkingService
    {
        /// <summary>How long after the submit a result can still be sent for AI marking.</summary>
        internal static readonly TimeSpan RequestWindow = TimeSpan.FromDays(30);

        /// <summary>Two AI markings that agree make a cached mark trusted for other students.</summary>
        internal const int TrustedConfirmations = 2;

        private const int MaxQuestionLength = 2000;
        private const int MaxFeedbackLength = 400;
        private const string SystemPromptResourceName = "ExamAiMarkingPrompt.md";
        private static readonly Lazy<string> SystemPrompt = new(ReadSystemPrompt);

        private bool Enabled => configuration.Value.GetValue<bool>("AiMarking:Enabled");

        public async Task<ResultData<ExamAiMarkingStatusDto>> GetStatusAsync(long userId)
        {
            try
            {
                var price = await PriceAsync();
                if (!Enabled || userId == 0)
                {
                    return new(OperationResult.Succeeded) { Data = new() { Enabled = Enabled, GemsPerAnswer = price } };
                }

                var subscription = await subscriptionQuotaService.Value.GetCurrentSubscriptionAsync(userId);
                var group = subscription.Data?.FeatureGroups?.FirstOrDefault(t => t.Features.Any(f => f.FeatureCode == FeatureCodes.AiMarking));
                return new(OperationResult.Succeeded)
                {
                    Data = group is null
                        ? new() { Enabled = true, GemsPerAnswer = price }
                        : new() { Enabled = true, Available = group.Remaining is not { } left || left >= Math.Max(price, 1), Left = group.Remaining, GemsPerAnswer = price },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<IReadOnlyList<long>>> GetMarkableQuestionIdsAsync(long examId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var questionIds = await uow.GetRepository<Exam>().GetManyQueryable(t => t.Id == examId).Select(t => t.QuestionIds).FirstOrDefaultAsync();
                List<long> ids = [.. ContentFields.QuestionIdsOf(questionIds)];
                var questions = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => ids.Contains(t.Id)).ToListAsync();
                return new(OperationResult.Succeeded) { Data = [.. questions.Where(ExamMarking.AiMarkable).Select(t => t.Id).Order()] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<ExamAiMarkRequestResultDto>> RequestAsync(long userId, long attemptId)
        {
            try
            {
                if (!Enabled)
                {
                    return Refused("disabled");
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var attempt = await uow.GetRepository<ExamAttempt>().GetManyQueryable(t => t.Id == attemptId).FirstOrDefaultAsync();
                if (attempt is null || attempt.Status != 1)
                {
                    return Refused("noResult");
                }

                if (attempt.UserId != userId)
                {
                    return Refused("accessDenied");
                }

                var row = await uow.GetRepository<ExamAnswerSheet>().GetManyQueryable(t => t.AttemptId == attempt.Id, tracking: true).FirstOrDefaultAsync();
                var sheet = ExamMarking.ReadSheet(row?.Answers);
                if (row is null || sheet.Written.Count == 0)
                {
                    return Refused("nothingToMark");
                }

                if (sheet.AiRequestedAt is not null)
                {
                    return new(OperationResult.Succeeded) { Data = new() { AlreadyRequested = true } };
                }

                var now = DateTimeOffset.UtcNow;
                if (row.CreationDate < now - RequestWindow)
                {
                    return Refused("tooLate");
                }

                List<long> ids = [.. sheet.Written.Keys];
                var questions = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
                List<ExamMarking.WrittenAnswer> markable = [.. sheet.Written
                    .Where(t => questions.TryGetValue(t.Key, out var question) && ExamMarking.AiMarkable(question, t.Value))
                    .Select(t => t.Value)];
                if (markable.Count == 0)
                {
                    return Refused("nothingToMark");
                }

                var status = (await GetStatusAsync(userId)).Data;
                if (status is not { Available: true })
                {
                    // Not an error to show as such: the page opens the plans that have AI marking (the offer) and, after the
                    // checkout, asks again for this same result.
                    var reason = status?.Left is not null ? "noQuota" : "noSubscription";
                    var offer = await subscriptionQuotaService.Value.GetRefusalAsync(userId, FeatureCodes.AiMarking);
                    return new(OperationResult.Failed)
                    {
                        Errors = [new() { Message = reason, Reference = reason }],
                        Data = new() { Offer = offer.Data },
                    };
                }

                foreach (var written in markable)
                {
                    written.SelfAwarded = written.Awarded;
                    written.SelfPointsMet = written.PointsMet;
                    written.By = ExamMarking.Ai;
                    written.Awarded = null;
                    written.PointsMet = null;
                    written.Feedback = null;
                }

                sheet.AiRequestedAt = now;
                row.Answers = ExamMarking.WriteSheet(sheet);
                row.SyncDate = now;
                _ = await uow.SaveChangesAsync();

                jobScheduler.Value.Schedule<IExamAiMarkingService>(t => t.MarkAsync(attemptId), TimeSpan.Zero);
                return new(OperationResult.Succeeded) { Data = new() { Queued = markable.Count } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task MarkAsync(long attemptId)
        {
            try
            {
                await MarkPendingAsync(attemptId);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                await GiveBackAsync(attemptId);
            }
        }

        private async Task MarkPendingAsync(long attemptId)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var attempt = await uow.GetRepository<ExamAttempt>().GetManyQueryable(t => t.Id == attemptId).FirstOrDefaultAsync();
            var row = await uow.GetRepository<ExamAnswerSheet>().GetManyQueryable(t => t.AttemptId == attemptId, tracking: true).FirstOrDefaultAsync();
            if (attempt?.UserId is not long userId || row is null)
            {
                return;
            }

            var sheet = ExamMarking.ReadSheet(row.Answers);
            List<KeyValuePair<long, ExamMarking.WrittenAnswer>> pending = [.. sheet.Written.Where(t => t.Value is { By: ExamMarking.Ai, Awarded: null })];
            if (pending.Count == 0)
            {
                return;
            }

            List<long> ids = [.. pending.Select(t => t.Key)];
            var questions = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
            var cached = await uow.GetRepository<ExamAnswerMarkCache>().GetManyQueryable(t => ids.Contains(t.QuestionId), tracking: true).ToListAsync();
            var price = await PriceAsync();

            // A trusted cached mark is free; anything else is charged before the AI call (and the charge saved, so a retried job
            // never charges it twice). No quota left: back to self-marking.
            List<Item> toAi = [];
            foreach (var (questionId, written) in pending)
            {
                if (!questions.TryGetValue(questionId, out var question) || !ExamMarking.AiMarkable(question))
                {
                    BackToSelf(written);
                    continue;
                }

                var item = new Item(question, written, QuestionHash(question), AnswerHash(written.Text));
                if (cached.Find(t => t.QuestionHash == item.QuestionKey && t.AnswerHash == item.AnswerKey) is { Confirmations: >= TrustedConfirmations } trusted)
                {
                    Apply(item, [.. PointIds(trusted.PointsMet)], trusted.Feedback);
                    trusted.Uses++;
                    continue;
                }

                // A price of 0 (an admin made it free) marks without charging anything.
                if (written.AiCharge is null && price > 0)
                {
                    var charge = await subscriptionQuotaService.Value.ConsumeQuotaAsync(new()
                    {
                        UserId = userId,
                        FeatureCode = FeatureCodes.AiMarking,
                        Amount = price,
                        IdentifierId = questionId,
                    });
                    if (charge.Data is not { Consumed: true, CurrentSubscriptionId: long subscriptionId })
                    {
                        BackToSelf(written);
                        continue;
                    }

                    written.AiCharge = subscriptionId;
                    written.AiGems = price;
                }

                toAi.Add(item);
            }

            row.Answers = ExamMarking.WriteSheet(sheet);
            row.SyncDate = DateTimeOffset.UtcNow;
            _ = await uow.SaveChangesAsync();
            if (toAi.Count == 0)
            {
                return;
            }

            var marked = await AskAiAsync(toAi);
            List<Item> done = [];
            foreach (var item in toAi)
            {
                if (marked?.GetValueOrDefault(toAi.IndexOf(item) + 1) is { } result)
                {
                    Apply(item, result.PointsMet, result.Feedback);
                    done.Add(item);
                }
                else
                {
                    await RefundAsync(userId, item.Question.Id, item.Written);
                    BackToSelf(item.Written);
                }
            }

            row.Answers = ExamMarking.WriteSheet(sheet);
            row.SyncDate = DateTimeOffset.UtcNow;
            _ = await uow.SaveChangesAsync();
            await RememberAsync(done);
        }

        /// <summary>After an unexpected failure: every answer still waiting goes back to self-marking, its unit refunded.</summary>
        private async Task GiveBackAsync(long attemptId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var userId = await uow.GetRepository<ExamAttempt>().GetManyQueryable(t => t.Id == attemptId).Select(t => t.UserId).FirstOrDefaultAsync();
                var row = await uow.GetRepository<ExamAnswerSheet>().GetManyQueryable(t => t.AttemptId == attemptId, tracking: true).FirstOrDefaultAsync();
                if (row is null || userId is not long user)
                {
                    return;
                }

                var sheet = ExamMarking.ReadSheet(row.Answers);
                foreach (var (questionId, written) in sheet.Written.Where(t => t.Value is { By: ExamMarking.Ai, Awarded: null }))
                {
                    await RefundAsync(user, questionId, written);
                    BackToSelf(written);
                }

                row.Answers = ExamMarking.WriteSheet(sheet);
                _ = await uow.SaveChangesAsync();
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
            }
        }

        /// <summary>One AI call for all the answers. Null when the call failed or its reply isn't the JSON asked for; otherwise
        /// the results by answer number, only for answers whose reply reads.</summary>
        private async Task<Dictionary<int, (IReadOnlyList<int> PointsMet, string? Feedback)>?> AskAiAsync(List<Item> items)
        {
            JsonArray answers = [];
            for (var i = 0; i < items.Count; i++)
            {
                var question = items[i].Question;
                answers.Add(new JsonObject
                {
                    ["n"] = i + 1,
                    ["question"] = Cut(ExamMarking.PlainTextOf(question.Question), MaxQuestionLength),
                    ["marks"] = ExamMarking.MarksOf(question),
                    ["markPoints"] = new JsonArray([.. ExamMarking.Points(question.MarkPoints).Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["text"] = t.Text, ["marks"] = t.Marks })]),
                    ["workedAnswer"] = Cut(ExamMarking.PlainTextOf(question.AnswerFull), MaxQuestionLength),
                    ["studentAnswer"] = items[i].Written.Text,
                });
            }

            var completion = await aiService.Value.CompleteAsync(new ChatCompletionRequestDto
            {
                SystemPrompt = SystemPrompt.Value,
                UserPrompt = new JsonObject { ["answers"] = answers }.ToJsonString(),
                MaxTokens = Math.Min(400 + (200 * items.Count), 6000),
                Temperature = 0,
            });
            if (completion.OperationResult is not OperationResult.Succeeded || string.IsNullOrWhiteSpace(completion.Data?.Content))
            {
                Logger.Value.LogWarning("AI marking call failed: {Errors}", string.Join(", ", completion.Errors?.Select(t => t.Message) ?? []));
                return null;
            }

            return ReadReply(completion.Data.Content, items.Count);
        }

        /// <summary>The model's reply as results by answer number: the JSON object in it (code fences allowed), each result with a
        /// valid <c>n</c> and a <c>pointsMet</c> list of numbers. Anything else in it is ignored.</summary>
        internal static Dictionary<int, (IReadOnlyList<int> PointsMet, string? Feedback)>? ReadReply(string content, int count)
        {
            var start = content.IndexOf('{', StringComparison.Ordinal);
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start)
            {
                return null;
            }

            try
            {
                if (JsonNode.Parse(content[start..(end + 1)])?["results"] is not JsonArray results)
                {
                    return null;
                }

                Dictionary<int, (IReadOnlyList<int>, string?)> read = [];
                foreach (var result in results.OfType<JsonObject>())
                {
                    if (result["n"] is JsonValue n && n.TryGetValue<int>(out var number) && number >= 1 && number <= count
                        && result["pointsMet"] is JsonArray met && met.All(t => t is JsonValue v && v.TryGetValue<int>(out _)))
                    {
                        var feedback = result["feedback"] is JsonValue f && f.TryGetValue<string>(out var text) ? Cut(text.SanitizePlainText()?.Trim(), MaxFeedbackLength) : null;
                        read[number] = ([.. met.Select(t => t!.GetValue<int>())], string.IsNullOrEmpty(feedback) ? null : feedback);
                    }
                }

                return read;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }

        /// <summary>The marks follow from the points met (only the question's own points count, capped at its marks): the AI never
        /// sets a number of marks itself.</summary>
        private static void Apply(Item item, IReadOnlyList<int> pointsMet, string? feedback)
        {
            var points = ExamMarking.Points(item.Question.MarkPoints);
            List<int> met = [.. pointsMet.Where(t => points.Any(p => p.Id == t)).Distinct().Order()];
            item.Written.PointsMet = met;
            item.Written.Awarded = ExamMarking.AwardedForPoints(points, met, ExamMarking.MarksOf(item.Question));
            item.Written.Feedback = feedback;
        }

        private static void BackToSelf(ExamMarking.WrittenAnswer written)
        {
            written.By = ExamMarking.Self;
            written.Awarded = written.SelfAwarded;
            written.PointsMet = written.SelfPointsMet;
            written.Feedback = null;
        }

        private async Task RefundAsync(long userId, long questionId, ExamMarking.WrittenAnswer written)
        {
            if (written.AiCharge is not long subscriptionId)
            {
                return;
            }

            var refund = await subscriptionQuotaService.Value.RefundQuotaAsync(new()
            {
                UserId = userId,
                UserSubscriptionId = subscriptionId,
                FeatureCode = FeatureCodes.AiMarking,
                Amount = written.AiGems ?? 1,
                IdentifierId = questionId,
            });
            if (refund.OperationResult is not OperationResult.Succeeded)
            {
                Logger.Value.LogWarning("AI marking refund failed for question {QuestionId}: {Errors}", questionId, string.Join(", ", refund.Errors?.Select(t => t.Message) ?? []));
            }

            written.AiCharge = null;
            written.AiGems = null;
        }

        /// <summary>Gems one answer costs: the admin setting, or its default when never set.</summary>
        private async Task<int> PriceAsync()
        {
            var settings = await applicationSettingsService.Value.GetApplicationSettingsAsync();
            return Math.Max(settings.Data?.AiMarkingGemsPerAnswer ?? ApplicationSettingsDto.DefaultAiMarkingGemsPerAnswer, 0);
        }

        /// <summary>Keeps the AI's marks for the next identical answers: a new entry, one more confirmation when the AI gave the same
        /// points again, or the new points (back to one confirmation) when it didn't. Best effort, in its own unit of work: a
        /// failure (two attempts adding the same answer at once) never loses the marks already saved on the sheet.</summary>
        private async Task RememberAsync(List<Item> items)
        {
            if (items.Count == 0)
            {
                return;
            }

            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<ExamAnswerMarkCache>();
                List<long> ids = [.. items.Select(t => t.Question.Id).Distinct()];
                var existing = await repository.GetManyQueryable(t => ids.Contains(t.QuestionId), tracking: true).ToListAsync();
                var model = configuration.Value.GetValue<string?>("Ai:OpenAi:Model");
                foreach (var item in items)
                {
                    var points = string.Join(',', item.Written.PointsMet ?? []);
                    var entry = existing.Find(t => t.QuestionId == item.Question.Id && t.QuestionHash == item.QuestionKey && t.AnswerHash == item.AnswerKey);
                    if (entry is null)
                    {
                        entry = new()
                        {
                            QuestionId = item.Question.Id,
                            QuestionHash = item.QuestionKey,
                            AnswerHash = item.AnswerKey,
                            Awarded = item.Written.Awarded ?? 0,
                            Max = ExamMarking.MarksOf(item.Question),
                            PointsMet = points,
                            Feedback = item.Written.Feedback,
                            Confirmations = 1,
                            Model = model,
                            CreationDate = DateTimeOffset.UtcNow,
                        };
                        repository.Add(entry);
                        existing.Add(entry);
                    }
                    else if (entry.PointsMet == points)
                    {
                        entry.Confirmations++;
                    }
                    else
                    {
                        entry.PointsMet = points;
                        entry.Awarded = item.Written.Awarded ?? 0;
                        entry.Feedback = item.Written.Feedback;
                        entry.Confirmations = 1;
                        entry.Model = model;
                    }
                }

                _ = await uow.SaveChangesAsync();
            }
            catch (Exception exc)
            {
                Logger.Value.LogWarning(exc, "AI marks could not be cached");
            }
        }

        /// <summary>What the question was when marked: its text, worked answer and mark points. An edit to any of them changes it.</summary>
        internal static string QuestionHash(ExamQuestion question) =>
            Sha256($"{question.Question}\n{question.AnswerFull}\n{question.MarkPoints}\n{ExamMarking.MarksOf(question)}");

        internal static string AnswerHash(string? answer) => Sha256(ExamMarking.Normalize(answer));

        private static string Sha256(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        private static IEnumerable<int> PointIds(string points) =>
            points.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(t => t > 0);

        private static string? Cut(string? text, int length) => text is null || text.Length <= length ? text : text[..length];

        private static ResultData<ExamAiMarkRequestResultDto> Refused(string reason) =>
            new(OperationResult.Failed) { Errors = [new() { Message = reason, Reference = reason }] };

        private static string ReadSystemPrompt()
        {
            using var stream = typeof(ExamAiMarkingService).Assembly.GetManifestResourceStream(SystemPromptResourceName)
                ?? throw new InvalidOperationException($"Missing embedded resource {SystemPromptResourceName}.");
            using StreamReader reader = new(stream);
            return reader.ReadToEnd();
        }

        private sealed record Item(ExamQuestion Question, ExamMarking.WrittenAnswer Written, string QuestionKey, string AnswerKey);
    }
}
