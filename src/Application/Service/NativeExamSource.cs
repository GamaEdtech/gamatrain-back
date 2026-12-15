namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Linq;
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Game;
    using GamaEdtech.Data.Dto.Identity;
    using GamaEdtech.Data.Dto.Provider.Core;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Domain.Specification.Exam;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.WebUtilities;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Exams from this backend's copy (<c>Exams</c>, <c>ExamQuestions</c>, <c>ExamAttempts</c>, the types copy, our users), answering
    /// the website's exam reads as gama-api does: the exam page, a question's page, a random practice question, the search's exam
    /// tab, and what the export and the exam page's samples read, and the MCP's exam building (NativeExamSource.Builder.cs).
    /// gama-api's Jalali dates are not sent: they mean nothing on this site. See docs/business/exams-migration.md.
    /// </summary>
    public sealed partial class NativeExamSource(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<NativeExamSource>> logger, Lazy<IFileService> fileService, Lazy<IConfiguration> configuration)
        : ServiceBase<NativeExamSource>(unitOfWorkProvider, httpContextAccessor, logger), IExamSource, IExamProfileContentService
    {
        // gama-api's statuses an exam is public in: 1 published, 5 cloned, 7 (an older published kind).
        private static readonly byte[] PublicStatuses = [.. PublishedExamSpecification.Statuses];

        // gama-api's exam types whose answers are a choice (normalAnswerTypes); any other is an "enhanced" (written) exam.
        private static readonly int[] NormalAnswerTypes = [1, 4, 5, 8, 9, 12, 13];

        // gama-api's participation price is 0 up to this many questions (staticValues freeExamTestsNum), then half price.
        private const int FreeExamQuestions = 500;
        private const int DefaultPerPage = 10;
        private const int MaxPerPage = 50;
        private const int MaxPerPageMore = 1000;


        public async Task<ResultData<ListDataSource<PublicProfileExamDto>>> GetPublishedByOwnerAsync(long ownerUserId, int limit)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var query = uow.GetRepository<Exam>().GetManyQueryable(new PublishedExamSpecification())
                    .Where(t => t.OwnerUserId == ownerUserId);
                var count = await query.CountAsync();
                if (count == 0)
                {
                    return new(OperationResult.Succeeded) { Data = new() { List = [], TotalRecordsCount = 0 } };
                }

                var rows = await query.OrderByDescending(t => t.CreationDate).ThenByDescending(t => t.Id)
                    .Take(limit)
                    .Select(t => new
                    {
                        t.Id,
                        t.Title,
                        t.Thumbnail,
                        t.CreationDate,
                        t.ViewCount,
                        t.ParticipantCount,
                        t.QuestionCount,
                        t.DurationMinutes,
                    })
                    .ToListAsync();
                var exams = rows.Select(t => new PublicProfileExamDto
                {
                    Id = t.Id,
                    Title = t.Title,
                    Slug = PastPaperOutput.TitleUrl(t.Title),
                    ThumbnailUri = ThumbnailUrl(t.Thumbnail),
                    CreationDate = t.CreationDate,
                    ViewCount = t.ViewCount,
                    ParticipantCount = t.ParticipantCount,
                    QuestionCount = t.QuestionCount,
                    DurationMinutes = t.DurationMinutes,
                }).ToList();

                return new(OperationResult.Succeeded) { Data = new() { List = exams, TotalRecordsCount = count } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<JsonObject>> GetExamDetailsAsync([NotNull] ExamInformationRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var exam = await uow.GetRepository<Exam>().GetManyQueryable(t => t.Id == requestDto.ExamId && !t.IsDeleted).FirstOrDefaultAsync();
                var owner = exam is not null && requestDto.UserId is long caller && exam.OwnerUserId == caller;
                if (exam is null || (!PublicStatuses.Contains(exam.Status) && !owner))
                {
                    return Failed<JsonObject>("noResult");
                }

                // A view is counted per fetch of a page that isn't the owner's.
                if (!owner && await CountViewAsync(uow, exam.Id))
                {
                    exam.ViewCount++;
                }

                var context = await LoadContextAsync(uow, [exam]);
                var data = Detail(exam, context);
                var now = DateTimeOffset.UtcNow;

                // gama-api's participation window: an exam without dates is open any time ("freetime"); one with dates opens at the
                // start and closes at the end, and a day after the end it is open again (gama-api clears the dates then).
                var timed = exam.StartDate is not null && !(exam.EndDate is { } end && now > end.AddDays(1));
                var started = !timed || exam.StartDate <= now;
                var finished = !timed || exam.EndDate <= now;
                var freetime = !timed;
                if (!timed)
                {
                    data["start_date"] = null;
                    data["end_date"] = null;
                }

                var attempt = requestDto.UserId is long userId
                    ? await uow.GetRepository<ExamAttempt>().GetManyQueryable(t => t.ExamId == exam.Id && t.UserId == userId)
                        .OrderByDescending(t => t.Id).Select(t => new { t.Id, t.Status }).FirstOrDefaultAsync()
                    : null;

                data["uid"] = requestDto.UserId is long uid ? Invariant(uid) : No();
                data["participable"] = PublicStatuses.Contains(exam.Status) && (!timed || (started && !(exam.EndDate <= now)));
                data["examUserData"] = attempt is null ? No() : new JsonObject { ["id"] = Invariant(attempt.Id), ["status"] = Invariant(attempt.Status) };
                data["owner"] = owner;
                data["admin"] = false;
                data["referee"] = false;
                data["teacher"] = false;
                data["referee_access"] = false;
                data["original"] = false;
                data["pdf"] = !string.IsNullOrEmpty(exam.FilePdf);
                data["fileSize"] = 0;
                data["price"] = Price(exam);
                data["clonedItem"] = exam.Status == 5;
                data["freetime"] = freetime;
                data["started"] = started;
                data["finished"] = finished;
                data["isAfterPartyTime"] = finished;
                data["participateTime"] = freetime || (started && !finished);
                if (!owner)
                {
                    data["file_original"] = null;
                }

                return new(OperationResult.Succeeded) { Data = data };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<IReadOnlyList<CoreExamTestResponse>>> GetExamSampleTestsAsync([NotNull] IReadOnlyList<long> testIds)
        {
            try
            {
                // The exam's own questions whatever their status: a question's status is its question-bank review, not whether it
                // may appear in its exam (taking the exam shows them all). Published exams' questions are often never confirmed
                // (0) or, from the exam import, at 2 (sandbox exam 2540: all 40), and gama-api refuses both anonymously.
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var questions = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => testIds.Contains(t.Id)).ToListAsync();
                var byId = questions.ToDictionary(t => t.Id);
                return new(OperationResult.Succeeded)
                {
                    Data = [.. testIds.Where(byId.ContainsKey).Select(id => SampleTest(byId[id]))],
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        private CoreExamTestResponse SampleTest(ExamQuestion question) => new()
        {
            Id = Invariant(question.Id),
            Code = question.Code,
            Question = ExamQuestionText.SplitTitle(question.Question).Question,
            Type = ExamQuestionText.TypeTitle(question.Type),
            OptionA = question.AnswerA,
            OptionB = question.AnswerB,
            OptionC = question.AnswerC,
            OptionD = question.AnswerD,
            QuestionFile = ImageUrl(question.QuestionFile),
            OptionAFile = ImageUrl(question.FileA),
            OptionBFile = ImageUrl(question.FileB),
            OptionCFile = ImageUrl(question.FileC),
            OptionDFile = ImageUrl(question.FileD),
            TrueAnswer = Invariant(question.TrueAnswer),
            AnswerFull = question.AnswerFull,
            AnswerFullFile = ImageUrl(question.AnswerFullFile),
            AnswerViewType = Invariant(question.AnswerViewType),
            TestImageAnswers = !string.IsNullOrEmpty(question.FileA),
            Paywall = new() { Locked = false },
        };

        public async Task<ResultData<JsonObject>> GetExamTestPageAsync([NotNull] string identity, bool full)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var questions = uow.GetRepository<ExamQuestion>().GetManyQueryable(t => t.Status == 1);
                var text = identity.Trim();
                var question = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    ? await questions.FirstOrDefaultAsync(t => t.Id == id || t.Code == text)
                    : await questions.FirstOrDefaultAsync(t => t.Code == text);
                if (question is null)
                {
                    return Failed<JsonObject>("permissionDenied");
                }

                var context = await LoadContextAsync(uow, [], [question]);
                var data = QuestionPage(question, context);
                if (full)
                {
                    data["tutorial_id"] = await FirstTutorialAsync(uow, FirstTopic(context.Place(question).Topics)) is long tutorial ? Invariant(tutorial) : No();
                }

                return new(OperationResult.Succeeded) { Data = data };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<JsonObject>> GetRandomExamTestAsync([NotNull] string query)
        {
            try
            {
                var search = Parse(query);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var questions = uow.GetRepository<ExamQuestion>().GetManyQueryable(t => t.Status == 1 && t.Type == 1 && t.Code != null);
                if (Number(search, "lesson") is long lesson)
                {
                    var place = await CurriculumLinking.PlaceAsync(uow, null, null, lesson, null);
                    questions = place.Syllabus is int syllabus ? questions.Where(t => t.CurriculumSyllabusId == syllabus) : questions.Where(t => false);
                }

                // gama-api tries the topic first and falls back to the whole subject.
                var topics = Number(search, "topic") is long topic
                    ? await CurriculumLinking.RowsOfAsync<Domain.Entity.Curriculum.CurriculumTopic>(uow, topic, t => t.LegacyId == topic, t => t.Id)
                    : [];
                var picked = topics.Count > 0
                    ? await PickAsync(questions.Where(TopicMatching.OnTopics<ExamQuestion>(uow.GetRepository<Domain.Entity.Curriculum.CurriculumContentTopic>().GetManyQueryable(),
                        CurriculumContentKind.ExamQuestion, topics)))
                    : null;
                picked ??= await PickAsync(questions);
                return picked is null ? Failed<JsonObject>("noResult") : new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        ["code"] = picked.Code,
                        ["testImgAnswers"] = !string.IsNullOrEmpty(picked.FileA),
                        // No practice limit while one is not decided (2026-11-17): never locked.
                        ["paywall"] = Paywall(),
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }

            static async Task<ExamQuestion?> PickAsync(IQueryable<ExamQuestion> source)
            {
                var count = await source.CountAsync();
                return count == 0 ? null : await source.OrderBy(t => t.Id).Skip(System.Security.Cryptography.RandomNumberGenerator.GetInt32(count)).FirstOrDefaultAsync();
            }
        }

        public async Task<ResultData<JsonObject>> SearchExamsAsync([NotNull] string query)
        {
            try
            {
                var search = Parse(query);
                var perPageLimit = search.ContainsKey("ineedmore") ? MaxPerPageMore : MaxPerPage;
                var perPage = Number(search, "perpage") is long p and > 0 ? (int)Math.Min(p, perPageLimit) : DefaultPerPage;
                var page = Number(search, "page") is long p2 and > 0 ? p2 : 1;

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var linked = await FilterAsync(uow, search);
                var exams = linked.Query;
                var total = await exams.CountAsync();
                // gama-api's English search always sorts by the exam's year and month, then the latest change (a linked list
                // by its groups first: own, GAMA, the other boards).
                var list = await CurriculumLinking.OrderFirst(exams, linked.Rank, t => t.EduYear, true).ThenByDescending(t => t.EduMonth).ThenByDescending(t => t.LastModifyDate).ThenByDescending(t => t.Id)
                    .Skip((int)((page - 1) * perPage)).Take(perPage).ToListAsync();
                var ranks = await linked.RanksAsync([.. list.Select(t => t.Id)]);
                var context = await LoadContextAsync(uow, list);
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        ["num"] = Invariant(total),
                        ["list"] = new JsonArray([.. list.Select(t =>
                        {
                            var item = SearchItem(t, context);
                            if (linked.IsLinked)
                            {
                                item["link_source"] = CurriculumLinking.Linked<Exam>.Source(ranks.GetValueOrDefault(t.Id));
                            }

                            return (JsonNode)item;
                        })]),
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        private const int RelatedExamCount = 3;

        /// <summary>A confirmed exam (gama-api's status 1): the only ones its related rows list.</summary>
        private const byte ConfirmedExamStatus = 1;

        /// <summary>
        /// gama-api's related exams (<c>Recommendation_lib::exams</c>) for a paper, exam or tutorial page: confirmed exams of the
        /// item's grade and subject, newest update first, then of its grade only, until there are 3. Never the exam itself.
        /// </summary>
        public async Task<ResultData<JsonArray>> GetRelatedExamsAsync([NotNull] string source, long id)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                if (await RelatedContent.FindAsync(uow, source, id) is not { } item)
                {
                    return Failed<JsonArray>("noResult");
                }

                var self = item.Own(RelatedContent.ExamKind);
                List<long> picked = [];
                var subject = item.Syllabus;
                while (picked.Count < RelatedExamCount)
                {
                    var query = uow.GetRepository<Exam>().GetManyQueryable(t => !t.IsDeleted && t.Status == ConfirmedExamStatus && t.Id != self && !picked.Contains(t.Id));
                    if (item.Level is int level)
                    {
                        query = query.Where(t => t.CurriculumQualificationId == level);
                    }

                    if (subject is int syllabus)
                    {
                        query = query.Where(t => t.CurriculumSyllabusId == syllabus);
                    }

                    picked.AddRange(await query.OrderByDescending(t => t.LastModifyDate).ThenByDescending(t => t.Id)
                        .Select(t => t.Id).Take(RelatedExamCount - picked.Count).ToListAsync());

                    // Not enough of the subject: the rest from the whole grade (gama-api's second round).
                    if (subject is null)
                    {
                        break;
                    }

                    subject = null;
                }

                return new(OperationResult.Succeeded) { Data = await RelatedRowsAsync(uow, picked) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>The published exams among <paramref name="ids"/> (the statuses every public exam list shows), in their
        /// order, as related rows (a school page's study resources). An exam unpublished since its id was picked is left out.</summary>
        public async Task<ResultData<JsonArray>> GetExamRowsAsync([NotNull] IReadOnlyList<long> ids)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                List<long> wanted = [.. ids];
                var published = await uow.GetRepository<Exam>()
                    .GetManyQueryable(t => wanted.Contains(t.Id) && !t.IsDeleted && PublicStatuses.Contains(t.Status))
                    .Select(t => t.Id).ToListAsync();
                return new(OperationResult.Succeeded) { Data = await RelatedRowsAsync(uow, [.. wanted.Where(published.Contains)]) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>These exams' related rows (search rows with their thumbnail), in the order of <paramref name="picked"/>.</summary>
        private async Task<JsonArray> RelatedRowsAsync(IUnitOfWork uow, List<long> picked)
        {
            var exams = await uow.GetRepository<Exam>().GetManyQueryable(t => picked.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
            var context = await LoadContextAsync(uow, [.. exams.Values]);
            JsonArray list = [];
            foreach (var exam in picked.Where(exams.ContainsKey).Select(t => exams[t]))
            {
                var row = SearchItem(exam, context);
                row["thumb_pic"] = ThumbnailUrl(exam.Thumbnail);
                list.Add(row);
            }

            return list;
        }

        public async Task<ResultData<ExamInformationResponseDto>> GetExamInformationAsync([NotNull] ExamInformationRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var exam = await uow.GetRepository<Exam>().GetManyQueryable(t => t.Id == requestDto.ExamId && !t.IsDeleted && PublicStatuses.Contains(t.Status)).FirstOrDefaultAsync();
                if (exam is null)
                {
                    return Failed<ExamInformationResponseDto>("noResult");
                }

                List<long> ids = [.. ContentFields.QuestionIdsOf(exam.QuestionIds)];
                var questions = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
                if (ids.Any(t => !questions.ContainsKey(t)))
                {
                    Logger.Value.LogError("Exam {ExamId}: {Missing} of {Count} questions are not in the copy", exam.Id, ids.Count(t => !questions.ContainsKey(t)), ids.Count);
                    return Failed<ExamInformationResponseDto>("GeneralError");
                }

                var context = await LoadContextAsync(uow, [exam], [.. questions.Values]);
                var owner = DisplayOwner(exam) is long ownerId ? context.Owners.GetValueOrDefault(ownerId) : null;
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Exam = new()
                        {
                            Title = exam.Title,
                            TestsCount = exam.QuestionCount,
                            StartDate = Written(exam.StartDate),
                            EndDate = Written(exam.EndDate),
                            ExamTime = Invariant(exam.DurationMinutes),
                            ExamType = Invariant(context.Place(exam).ExamType),
                            Type = Invariant(exam.Type),
                            Level = exam.Level switch
                            {
                                1 => "Easy",
                                2 => "Medium",
                                3 => "Hard",
                                null or 0 => null,
                                _ => Invariant(exam.Level),
                            },
                            Author = string.Join(' ', new[] { owner?.FirstName, owner?.LastName }.Where(t => !string.IsNullOrWhiteSpace(t))),
                            AuthorCoreId = exam.CoreOwnerId,
                            Topics = [.. TopicIds(context.Place(exam).Topics).Select(t => context.Items.GetValueOrDefault(t)).OfType<LookupItem>()
                                .OrderBy(t => t.ListOrder).Select(t => (t.Title ?? string.Empty).Replace("**", string.Empty, StringComparison.Ordinal).Trim())
                                .Where(t => t.Length > 0)],
                        },
                        Tests = [.. ids.Select(t => questions[t]).Select(t => new ExamInformationResponseDto.TestDto
                        {
                            Question = ExamQuestionText.SplitTitle(t.Question).Question,
                            QuestionFile = ImageUrl(t.QuestionFile),
                            OptionA = t.AnswerA,
                            OptionAFile = ImageUrl(t.FileA),
                            OptionB = t.AnswerB,
                            OptionBFile = ImageUrl(t.FileB),
                            OptionC = t.AnswerC,
                            OptionCFile = ImageUrl(t.FileC),
                            OptionD = t.AnswerD,
                            OptionDFile = ImageUrl(t.FileD),
                            CorrectOption = t.TrueAnswer switch
                            {
                                1 => 'A',
                                2 => 'B',
                                3 => 'C',
                                4 => 'D',
                                _ => null,
                            },
                            AnswerHtml = string.IsNullOrWhiteSpace(t.AnswerFull) ? null : t.AnswerFull,
                            AnswerFile = ImageUrl(t.AnswerFullFile),
                            QuestionType = ExamQuestionText.TypeTitle(t.Type),
                            AnswerViewType = Invariant(t.AnswerViewType),
                            TestImageAnswers = !string.IsNullOrEmpty(t.FileA),
                        })],
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<int>> GetExamQuestionCountAsync([NotNull] ExamInformationRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var questionIds = await uow.GetRepository<Exam>().GetManyQueryable(t => t.Id == requestDto.ExamId && !t.IsDeleted && PublicStatuses.Contains(t.Status))
                    .Select(t => t.QuestionIds).FirstOrDefaultAsync();
                return questionIds is null && !await uow.GetRepository<Exam>().AnyAsync(t => t.Id == requestDto.ExamId && !t.IsDeleted && PublicStatuses.Contains(t.Status))
                    ? Failed<int>("noResult")
                    : new(OperationResult.Succeeded) { Data = ContentFields.QuestionIdsOf(questionIds).Count() };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        // gama-api's older result summary: never built here, and nothing calls it.
        public Task<ResultData<ExamResultResponseDto>> GetExamResultAsync([NotNull] ExamResultRequestDto requestDto) => NotAvailableAsync<ExamResultResponseDto>();













        /// <summary>gama-api's participation and PDF prices (<c>price</c>): participation is free up to 500 questions, then half a
        /// unit each; the PDF a unit per question; both rounded to the nearest 10 (gama-api's English <c>standardPrice</c>).</summary>
        internal static JsonObject Price(Exam exam)
        {
            var participation = PublicStatuses[..2].Contains(exam.Status) && exam.QuestionCount > FreeExamQuestions
                ? RoundTen(exam.QuestionCount * 0.5m)
                : 0;
            return new()
            {
                ["participation"] = new JsonObject { ["price"] = participation },
                ["pdf"] = new JsonObject { ["price"] = RoundTen(exam.QuestionCount) },
            };

            static long RoundTen(decimal value) => (long)Math.Round(value / 10, MidpointRounding.AwayFromZero) * 10;
        }

        // gama-api sends false for a missing value in these fields.
        private static JsonValue No() => JsonValue.Create(false);

        private static JsonObject Paywall() => new() { ["locked"] = false, ["limit"] = false, ["usage"] = false, ["remained"] = 0 };

        /// <summary>The exam page's fields (gama-api's <c>exams/{id}</c> with <c>outputBuilder('detail')</c>), before the caller's own.</summary>
        private JsonObject Detail(Exam exam, Context context)
        {
            var data = new JsonObject
            {
                ["id"] = Invariant(exam.Id),
                ["clone_id"] = Invariant(exam.CloneId ?? 0),
                ["user_"] = Invariant(exam.CoreOwnerId),
                ["referee"] = false,
                ["user_type"] = Invariant(exam.UserType),
                ["section"] = Invariant(context.Place(exam).Board),
                ["base"] = Invariant(context.Place(exam).Grade),
                ["course"] = null,
                ["lesson"] = Invariant(context.Place(exam).Subject),
                ["topics"] = context.Place(exam).Topics ?? string.Empty,
                ["type"] = Invariant(exam.Type),
                ["azmoon_type"] = Invariant(context.Place(exam).ExamType),
                ["holding_level"] = Invariant(exam.HoldingLevel),
                ["state"] = exam.State,
                ["area"] = Invariant(exam.Area),
                ["school"] = Invariant(exam.School),
                ["level"] = Invariant(exam.Level ?? 0),
                ["title"] = exam.Title,
                ["tests"] = new JsonArray([.. ContentFields.QuestionIdsOf(exam.QuestionIds).Select(t => (JsonNode)Invariant(t)!)]),
                ["tests_num"] = Invariant(exam.QuestionCount),
                ["tests_combination"] = Invariant(exam.QuestionsCombination),
                ["start_date"] = Written(exam.StartDate),
                ["end_date"] = Written(exam.EndDate),
                ["azmoon_time"] = Invariant(exam.DurationMinutes),
                ["code"] = exam.Code,
                ["edu_year"] = Invariant(exam.EduYear),
                // gama-api sends a missing month as "0" (the copy keeps it as none).
                ["edu_month"] = Invariant(exam.EduMonth ?? 0),
                ["file_original"] = exam.FileOriginal,
                ["page_break_points"] = exam.PageBreakPoints,
                ["participants_num"] = Invariant(exam.ParticipantCount),
                ["status"] = Invariant(exam.Status),
                ["msg"] = exam.Message,
                ["review"] = Invariant(exam.Review ?? 0),
                ["metadata"] = Metadata(exam.Metadata),
                ["views"] = Invariant(exam.ViewCount),
                ["downloads"] = Invariant(exam.DownloadCount),
                ["subdate"] = PastPaperOutput.Written(exam.CreationDate),
                ["up_date"] = Written(exam.LastModifyDate),
                ["user_id"] = Invariant(exam.CoreOwnerId),
                ["bookmark"] = false,
            };
            AddOwner(data, exam, context);
            AddTitles(data, exam, context);

            // gama-api's exam page sends its topics decoded (topicsDecoder, as a tutorial's page does); none stay "".
            if (context.Place(exam).Topics is { Length: > 0 } examTopics)
            {
                data["topics"] = NativeTutorialSource.TopicInfo(examTopics, new(context.Items, new Dictionary<long, NativeTutorialSource.OwnerInfo>()));
            }

            data["participable"] = false;
            data["isEnhanced"] = !NormalAnswerTypes.Contains(exam.Type);
            data["title_url"] = PastPaperOutput.TitleUrl(exam.Title);
            data["negative_point"] = exam.ScoreType == 2;
            data["edu_month_title"] = PastPaperOutput.MonthTitle(exam.EduMonth);
            data["thumb_pic_url"] = ThumbnailUrl(exam.Thumbnail);

            // gama-api merges the metadata's keys (e.g. the paper it was built from) into the exam.
            if (data["metadata"] is JsonObject metadata)
            {
                foreach (var (key, value) in metadata)
                {
                    if (!data.ContainsKey(key))
                    {
                        data[key] = value?.DeepClone();
                    }
                }
            }

            return data;
        }

        /// <summary>An exam in the search's exam tab (gama-api's search item).</summary>
        private JsonObject SearchItem(Exam exam, Context context)
        {
            var data = new JsonObject
            {
                ["id"] = Invariant(exam.Id),
                ["code"] = exam.Code,
                ["user_id"] = Invariant(exam.CoreOwnerId),
                ["section"] = Invariant(context.Place(exam).Board),
                ["course"] = null,
                ["base"] = Invariant(context.Place(exam).Grade),
                ["lesson"] = Invariant(context.Place(exam).Subject),
                ["azmoon_type"] = Invariant(context.Place(exam).ExamType),
                ["topics"] = context.Place(exam).Topics ?? string.Empty,
                ["level"] = Invariant(exam.Level ?? 0),
                ["title"] = exam.Title,
                ["tests_num"] = Invariant(exam.QuestionCount),
                ["start_date"] = Written(exam.StartDate),
                ["end_date"] = Written(exam.EndDate),
                ["azmoon_time"] = Invariant(exam.DurationMinutes),
                ["participants_num"] = Invariant(exam.ParticipantCount),
                ["status"] = Invariant(exam.Status),
                ["subdate"] = PastPaperOutput.Written(exam.CreationDate),
                ["up_date"] = Written(exam.LastModifyDate),
            };
            AddOwner(data, exam, context);
            AddTitles(data, exam, context);
            // The image the result's card shows: an exam's subject picture. See docs/api/endpoints.md, SearchController.
            data["cover_pic"] = (string?)data["lesson_pic"];
            data["title_url"] = PastPaperOutput.TitleUrl(exam.Title);
            data["identity"] = DisplayOwner(exam) is long id && context.Owners.GetValueOrDefault(id)?.Handle is { Length: > 0 } handle ? $"@{handle}" : null;
            return data;
        }

        /// <summary>A question's public page (gama-api's <c>examTests/{code}</c> with <c>outputBuilder('detail')</c>).</summary>
        private JsonObject QuestionPage(ExamQuestion question, Context context)
        {
            var (title, text) = ExamQuestionText.SplitTitle(question.Question);
            var place = context.Place(question);
            var topic = FirstTopic(place.Topics);
            var owner = question.OwnerUserId is long ownerId ? context.Owners.GetValueOrDefault(ownerId) : null;
            var data = new JsonObject
            {
                ["id"] = Invariant(question.Id),
                ["user_"] = Invariant(question.CoreOwnerId),
                ["code"] = question.Code,
                ["section"] = Invariant(place.Board ?? 0),
                ["base"] = Invariant(place.Grade ?? 0),
                ["course"] = Invariant(0),
                ["lesson"] = Invariant(place.Subject ?? 0),
                ["direction"] = question.Direction,
                ["topic"] = Invariant(topic),
                ["level"] = Invariant(question.Level ?? 0),
                ["type"] = ExamQuestionText.TypeTitle(question.Type),
                ["enhanced_title"] = question.EnhancedTitle,
                ["question"] = text,
                ["q_file"] = ImageUrl(question.QuestionFile) ?? string.Empty,
                ["answer_a"] = question.AnswerA,
                ["answer_b"] = question.AnswerB,
                ["answer_c"] = question.AnswerC,
                ["answer_d"] = question.AnswerD,
                ["answer_full"] = question.AnswerFull ?? string.Empty,
                ["answer_view_type"] = Invariant(question.AnswerViewType),
                ["a_file"] = ImageUrl(question.FileA) ?? string.Empty,
                ["b_file"] = ImageUrl(question.FileB) ?? string.Empty,
                ["c_file"] = ImageUrl(question.FileC) ?? string.Empty,
                ["d_file"] = ImageUrl(question.FileD) ?? string.Empty,
                ["answer_full_file"] = ImageUrl(question.AnswerFullFile) ?? string.Empty,
                ["true_answer"] = Invariant(question.TrueAnswer),
                ["resource"] = question.Resource,
                ["answers_stat"] = Metadata(question.AnswersStat),
                ["subdate"] = PastPaperOutput.Written(question.CreationDate),
                ["up_date"] = question.LastModifyDate is { } changed && changed != question.CreationDate ? PastPaperOutput.Written(changed) : null,
                ["hasVideo"] = false,
                ["first_name"] = owner?.FirstName,
                ["last_name"] = owner?.LastName,
                ["avatar"] = fileService.Value.GetStaticFileUrl(new() { FileId = owner?.AvatarId, ContainerType = ContainerType.User }),
                ["owner"] = false,
            };
            string? Title(int? id) => id is > 0 && context.Items.TryGetValue(id.Value, out var item) ? item.Title : null;
            data["section_title"] = Title(place.Board);
            data["base_title"] = Title(place.Grade);
            data["lesson_title"] = Title(place.Subject);
            data["topic_title"] = Title(topic)?.Replace("**", string.Empty, StringComparison.Ordinal).Trim();
            data["title"] = title;
            data["testImgAnswers"] = !string.IsNullOrEmpty(question.FileA);
            var plain = ExamQuestionText.PlainText(text);
            var shortText = plain.Length > 160 ? plain[..160].TrimEnd() + "…" : plain;
            var urlText = plain.Length > 100 ? plain[..100] : plain;
            var enhanced = !string.IsNullOrWhiteSpace(question.EnhancedTitle);
            data["pageTitle"] = enhanced ? question.EnhancedTitle : $"{shortText} | {data["lesson_title"]} {data["base_title"]}";
            data["pageDescription"] = enhanced ? question.EnhancedTitle : plain;
            data["title_url"] = PastPaperOutput.TitleUrl(enhanced ? question.EnhancedTitle : urlText);
            data["paywall"] = Paywall();
            return data;
        }

        /// <summary>gama-api's search filters for exams: published, not deleted; a topic (with its linked topics), else the subject
        /// or the board, course and grade (each with the topics imported into it); the title, exam type, kind, date status and a
        /// question it holds.</summary>
        private static async Task<CurriculumLinking.Linked<Exam>> FilterAsync(IUnitOfWork uow, Dictionary<string, string?> search)
        {
            var query = uow.GetRepository<Exam>().GetManyQueryable(t => t.Status == 1 && !t.IsDeleted);
            if (search.GetValueOrDefault("title") is { Length: > 0 } title)
            {
                var text = title.Trim();
                query = query.Where(t => t.Title!.Contains(text));
            }

            if ((Number(search, "exam_type") ?? Number(search, "azmoon_type")) is long examType)
            {
                var examTypes = examType == -1 ? [] : await CurriculumLinking.RowsOfAsync<Domain.Entity.Curriculum.CurriculumExamType>(uow, examType, t => t.LegacyId == examType, t => t.Id);
                query = examType == -1
                    ? query.Where(t => t.CurriculumExamTypeId == null)
                    : query.Where(t => t.CurriculumExamTypeId != null && examTypes.Contains(t.CurriculumExamTypeId.Value));
            }

            if (Number(search, "examOpen") is long open)
            {
                query = open == 1 ? query.Where(t => t.Type == 1) : query.Where(t => t.Type != 1);
            }

            if (Number(search, "level") is long level)
            {
                query = query.Where(t => t.Level == level);
            }

            if (Number(search, "test_id") is long testId)
            {
                var key = testId.ToString(CultureInfo.InvariantCulture);
                query = query.Where(t => t.QuestionIds == key || t.QuestionIds!.StartsWith(key + ",") || t.QuestionIds.EndsWith("," + key) || t.QuestionIds.Contains("," + key + ","));
            }

            var now = DateTimeOffset.UtcNow;
            query = Number(search, "date_status") switch
            {
                1 => query.Where(t => t.StartDate == null || (t.StartDate <= now && t.EndDate > now)),
                2 => query.Where(t => t.StartDate != null && t.StartDate > now),
                3 => query.Where(t => t.StartDate != null && t.EndDate < now),
                _ => query,
            };

            // The deepest place brings in its linked topics from the curriculum (one hop through GAMA, the board's tab scope,
            // ranked); a place the curriculum doesn't know is only itself. The request's old ids are translated to curriculum
            // rows here, and exams matched on their curriculum keys.
            var lessonId = Number(search, "lesson");
            var sectionId = Number(search, "section");
            var gradeId = Number(search, "base");
            var topicId = Number(search, "topic");
            var place = await CurriculumLinking.PlaceAsync(uow, sectionId, gradeId, lessonId, Number(search, "course"));
            System.Linq.Expressions.Expression<Func<Exam, bool>> ownPlace = place switch
            {
                { None: true } => t => false,
                { Syllabus: int syllabus } => t => t.CurriculumSyllabusId == syllabus,
                _ => t => (place.Board == null || t.CurriculumBoardId == place.Board) && (place.Level == null || t.CurriculumQualificationId == place.Level),
            };
            return await CurriculumLinking.LinkAsync(uow, query, CurriculumContentKind.Exam, CurriculumContentTab.Exams, place, topicId, ownPlace);
        }

        private void AddOwner(JsonObject data, Exam exam, Context context)
        {
            var owner = DisplayOwner(exam) is long id ? context.Owners.GetValueOrDefault(id) : null;
            string? sex = null;
            if (owner?.Gender == GenderType.Male)
            {
                sex = "1";
            }
            else if (owner?.Gender == GenderType.Female)
            {
                sex = "2";
            }

            data["username"] = "0";
            data["first_name"] = owner?.FirstName;
            data["last_name"] = owner?.LastName;
            data["sex"] = sex;
            // Our user's avatar; none means null, and the website shows its own default picture.
            data["avatar"] = fileService.Value.GetStaticFileUrl(new() { FileId = owner?.AvatarId, ContainerType = ContainerType.User });
        }

        private void AddTitles(JsonObject data, Exam exam, Context context)
        {
            string? Title(int? id) => id is > 0 && context.Items.TryGetValue(id.Value, out var item) ? item.Title : null;
            var place = context.Place(exam);
            data["section_title"] = Title(place.Board);
            data["base_title"] = Title(place.Grade);
            data["course_title"] = null;
            data["lesson_title"] = Title(place.Subject);
            data["lesson_pic"] = place.Subject is int subject && context.Items.TryGetValue(subject, out var item) && !string.IsNullOrWhiteSpace(item.Picture)
                ? fileService.Value.GetStaticFileUrl(new() { FileId = item.Picture, ContainerType = ContainerType.SubjectPicture })
                : null;
            data["azmoon_type_title"] = Title(place.ExamType);
        }

        internal sealed record Context(IReadOnlyDictionary<int, LookupItem> Items, IReadOnlyDictionary<long, OwnerInfo> Owners,
            IReadOnlyDictionary<long, CurriculumLegacyIds.Place>? Exams = null, IReadOnlyDictionary<long, CurriculumLegacyIds.Place>? Questions = null)
        {
            /// <summary>The exam's place as the API prints it (old ids), from its curriculum keys.</summary>
            public CurriculumLegacyIds.Place Place(Exam exam) => Exams?.GetValueOrDefault(exam.Id) ?? CurriculumLegacyIds.Place.None;

            /// <summary>The question's place as the API prints it (old ids), from its curriculum keys.</summary>
            public CurriculumLegacyIds.Place Place(ExamQuestion question) => Questions?.GetValueOrDefault(question.Id) ?? CurriculumLegacyIds.Place.None;
        }

        internal sealed record OwnerInfo(string? FirstName, string? LastName, string? AvatarId, GenderType? Gender, string? Handle);

        /// <summary>The user shown as an exam's author: its owner here, or (when the gama-api owner has no account here) the past
        /// papers' fallback user (<c>Migration:PastPapers:FallbackOwnerUserId</c>), so an exam always shows an author.</summary>
        private long? DisplayOwner(Exam exam) => exam.OwnerUserId
            ?? (configuration.Value.GetValue<long?>("Migration:PastPapers:FallbackOwnerUserId") is long fallback and > 0 ? fallback : null);

        private Task<Context> LoadContextAsync(IUnitOfWork uow, IReadOnlyCollection<Exam> exams, IReadOnlyCollection<ExamQuestion>? questions = null)
            => LoadContextAsync(uow, exams, questions, [.. exams.Select(DisplayOwner).OfType<long>()]);

        private static async Task<Context> LoadContextAsync(IUnitOfWork uow, IReadOnlyCollection<Exam> exams, IReadOnlyCollection<ExamQuestion>? questions, IReadOnlyCollection<long> examOwners)
        {
            var examPlaces = await CurriculumLegacyIds.ExamsAsync(uow, exams);
            var questionPlaces = await CurriculumLegacyIds.QuestionsAsync(uow, questions ?? []);
            HashSet<int> ids = [];
            foreach (var place in examPlaces.Values)
            {
                ids.UnionWith(new int?[] { place.Board, place.Grade, place.Subject, place.ExamType }.OfType<int>());
                ids.UnionWith(TopicIds(place.Topics));
            }

            foreach (var place in questionPlaces.Values)
            {
                ids.UnionWith(new int?[] { place.Board, place.Grade, place.Subject, FirstTopic(place.Topics) }.OfType<int>());
            }

            List<int> itemIds = [.. ids];
            var items = await CurriculumLookup.LoadAsync(uow, itemIds);

            List<long> ownerIds = [.. examOwners.Concat((questions ?? []).Select(t => t.OwnerUserId).OfType<long>()).Distinct()];
            var owners = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => ownerIds.Contains(t.Id))
                .Select(t => new { t.Id, t.FirstName, t.LastName, t.AvatarId, t.Gender, t.Handle })
                .ToDictionaryAsync(t => t.Id, t => new OwnerInfo(t.FirstName, t.LastName, t.AvatarId, t.Gender, t.Handle));
            return new(items, owners, examPlaces, questionPlaces);
        }

        /// <summary>The first published tutorial of a topic by its order (gama-api's <c>tutorial_id</c> on a full question page).</summary>
        private static async Task<long?> FirstTutorialAsync(IUnitOfWork uow, int? topic)
        {
            if (topic is not int id)
            {
                return null;
            }

            var topics = await CurriculumLinking.RowsOfAsync<Domain.Entity.Curriculum.CurriculumTopic>(uow, id, t => t.LegacyId == id, t => t.Id);
            return await uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Status == TutorialStatus.Confirmed)
                .Where(TopicMatching.OnTopics<Tutorial>(uow.GetRepository<Domain.Entity.Curriculum.CurriculumContentTopic>().GetManyQueryable(), CurriculumContentKind.Tutorial, topics))
                .OrderBy(t => t.TopicOrder).ThenBy(t => t.Id).Select(t => (long?)t.Id).FirstOrDefaultAsync();
        }

        private static async Task<bool> CountViewAsync(IUnitOfWork uow, long id)
        {
            try
            {
                _ = await uow.GetRepository<Exam>().GetManyQueryable(t => t.Id == id).ExecuteUpdateAsync(t => t.SetProperty(p => p.ViewCount, p => p.ViewCount + 1));
                return true;
            }
            catch (InvalidOperationException)
            {
                // The test database can't run a bulk update; a missed view never fails the page.
                return false;
            }
        }

        private string? ImageUrl(string? file) => string.IsNullOrWhiteSpace(file) || file == "0"
            ? null
            : fileService.Value.GetStaticFileUrl(new() { FileId = file.Trim(), ContainerType = ContainerType.ExamImage });

        private string? ThumbnailUrl(string? thumbnail) => string.IsNullOrWhiteSpace(thumbnail)
            ? null
            : fileService.Value.GetStaticFileUrl(new() { FileId = thumbnail.Replace("uploads/thumbs/", string.Empty, StringComparison.Ordinal), ContainerType = ContainerType.Thumbnail });

        private static JsonNode? Metadata(string? json)
        {
            try
            {
                return string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json);
            }
            catch (System.Text.Json.JsonException)
            {
                return json;
            }
        }

        private static IEnumerable<int> TopicIds(string? topics) =>
            (topics ?? string.Empty).Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(t => t > 0);

        private static int? FirstTopic(string? topics) => TopicIds(topics).Select(t => (int?)t).FirstOrDefault();

        private static Dictionary<string, string?> Parse(string query) =>
            QueryHelpers.ParseQuery(query.StartsWith('?') ? query : "?" + query).ToDictionary(t => t.Key, t => (string?)t.Value.ToString(), StringComparer.Ordinal);

        private static long? Number(Dictionary<string, string?> search, string key) =>
            search.TryGetValue(key, out var value) && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number != 0
                ? number
                : null;

        private static string? Written(DateTimeOffset? date) => date is { } value ? PastPaperOutput.Written(value) : null;

        private static string? Invariant(long? value) => value?.ToString(CultureInfo.InvariantCulture);

        private static ResultData<T> Failed<T>(string error) => new(OperationResult.Failed) { Errors = [new() { Message = error, Reference = error }] };

        private static Task<ResultData<T>> NotAvailableAsync<T>() => Task.FromResult(new ResultData<T>(OperationResult.NotValid)
        {
            Errors = [new() { Message = "Not available.", Reference = "notAvailable" }],
        });
    }
}
