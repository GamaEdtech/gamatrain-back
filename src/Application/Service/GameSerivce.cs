namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Security.Cryptography;
    using System.Threading.Tasks;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.Exam;
    using GamaEdtech.Data.Dto.Game;
    using GamaEdtech.Data.Dto.Transaction;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    public class GameService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<IStringLocalizer<GameService>> localizer, Lazy<ILogger<GameService>> logger, Lazy<ITransactionService> transactionService
        , Lazy<ICacheProvider> cacheProvider, Lazy<IExamSource> examSource, Lazy<IApplicationSettingsService> applicationSettingsService
        , Lazy<ISubscriptionQuotaService> subscriptionQuotaService, Lazy<IJobScheduler> jobScheduler)
        : LocalizableServiceBase<GameService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IGameService
    {
        private const string Prefix = "COIN_";

        // How long after finishing an exam its review reminder goes: time to see the result first.
        private static readonly TimeSpan ExamReviewReminderDelay = TimeSpan.FromMinutes(30);

        public async Task<ResultData<IEnumerable<CoinDto>>> EasterEggFortuneWheelAsync()
        {
            try
            {
                var maxGeneratedCoin = RandomNumberGenerator.GetInt32(3);
                if (maxGeneratedCoin == 0)
                {
                    return new(OperationResult.Succeeded);
                }

                var coins = new List<CoinDto>(maxGeneratedCoin);
                for (var i = 0; i < maxGeneratedCoin; i++)
                {
                    var roll = RandomNumberGenerator.GetInt32(1, 11);

                    var coinType = roll switch
                    {
                        <= 6 => CoinType.Bronze,
                        <= 9 => CoinType.Silver,
                        _ => CoinType.Gold,
                    };

                    var coin = new CoinDto
                    {
                        CoinType = coinType,
                        Id = Guid.NewGuid(),
                        ExpirationTime = DateTimeOffset.UtcNow.AddMinutes(10),
                    };
                    coins.Add(coin);
                    await cacheProvider.Value.SetAsync($"{Prefix}{coin.Id}", coin.CoinType, new Microsoft.Extensions.Caching.Distributed.DistributedCacheEntryOptions
                    {
                        AbsoluteExpiration = coin.ExpirationTime,
                    });
                }

                return new(OperationResult.Succeeded) { Data = coins };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<long>> EasterEggPointsAsync([NotNull] EasterEggPointsRequestDto requestDto)
        {
            try
            {
                var key = $"{Prefix}{requestDto.Id}";
                var coin = await cacheProvider.Value.GetAsync<CoinType>(key);
                if (coin is null)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = "Id is Invalid or has been Expired" },] };
                }

                await cacheProvider.Value.RemoveAsync(key);

                var points = await applicationSettingsService.Value.GetSettingAsync<long>(coin.Name.ToEnumeration<CoinType, byte>().ApplicationSettingsName);
                if (points.Data > 0)
                {
                    var transactionRequest = new CreateTransactionRequestDto
                    {
                        UserId = requestDto.UserId,
                        Points = points.Data,
                        Description = "the Easter Egg game.",
                        TransactionType = TransactionType.EasterEgg,
                    };
                    var result = await transactionService.Value.IncreaseBalanceAsync(transactionRequest);

                    return new(result.OperationResult)
                    {
                        Errors = result.Errors,
                        Data = result.Data > 0 ? transactionRequest.Points : 0,
                    };
                }

                return new(OperationResult.Succeeded)
                {
                    Data = 0,
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// Whether this attempt's score beats every earlier finished attempt of the same exam by the user (gama-api's copied
        /// ones included). A first attempt has nothing to beat.
        /// </summary>
        private static async Task<bool> BeatsBestAsync(IUnitOfWork uow, long userId, ExamAttempt attempt, double percent)
        {
            var earlier = await uow.GetRepository<ExamAttempt>().GetManyQueryable(t => t.UserId == userId && t.ExamId == attempt.ExamId
                    && t.Id != attempt.Id && t.Status == 1 && t.ResultScore != null)
                .Select(t => t.ResultScore).ToListAsync();
            var scores = earlier.Select(t => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : (double?)null)
                .Where(t => t is not null).Select(t => t!.Value).ToList();
            return scores.Count > 0 && percent > scores.Max();
        }

        public async Task<ResultData<SpendPointsResponseDto>> SpendPointsAsync([NotNull] SpendPointsRequestDto requestDto)
        {
            try
            {
                // A charge must say what it pays for. Without a content type it used to fall to the test-download quota, so any
                // caller (the old points -> $GET token withdraw did) could spend a subscriber's quota and keep its points.
                if (requestDto.ContentType is null)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = "Say what this pays for." }] };
                }

                // Multimedia was removed with gama-api (2026-12): nothing of it is sold any more. Its mapping stays for refunds of
                // old charges.
                if (requestDto.ContentType == ContentType.Multimedia)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = "This content can't be bought." }] };
                }

                var (featureCode, _) = MapContentType(requestDto.ContentType);
                var quotaResult = await subscriptionQuotaService.Value.ConsumeQuotaAsync(new() { UserId = requestDto.UserId, FeatureCode = featureCode, Amount = requestDto.QuotaAmount, IdentifierId = requestDto.IdentifierId });
                if (quotaResult.OperationResult is not OperationResult.Succeeded)
                {
                    return new(OperationResult.Failed) { Errors = quotaResult.Errors };
                }

                if (quotaResult.Data!.Consumed)
                {
                    // Covered by the user's subscription quota: no wallet debit, no Transaction row.
                    // CurrentSubscriptionId carries forward which subscription got charged (see
                    // ConsumeQuotaResponseDto.CurrentSubscriptionId's doc) - callers that need to reverse this
                    // exact charge later (RefundPointsAsync below) need it to know which bucket to credit back.
                    return new(OperationResult.Succeeded)
                    {
                        Data = new() { Spent = true, PaidBy = SpendSource.SubscriptionQuota, RemainingQuota = quotaResult.Data.RemainingQuota, CurrentSubscriptionId = quotaResult.Data.CurrentSubscriptionId },
                    };
                }

                // Not covered by the plan: points never pay for anything (since 2026-12-17 they are XP for the leaderboard and
                // badges only), so the answer is the plan to get: the reason and the upgrade suggestions for the paywall.
                var reason = quotaResult.Data.Reason;
                return new(OperationResult.Failed)
                {
                    Errors = [new() { Message = RefusalMessage(reason) },],
                    Data = new()
                    {
                        Spent = false,
                        Reason = reason,
                        CurrentSubscriptionId = quotaResult.Data.CurrentSubscriptionId,
                        CurrentPlanId = quotaResult.Data.CurrentPlanId,
                        CurrentPlanTitle = quotaResult.Data.CurrentPlanTitle,
                        UpgradeSuggestions = quotaResult.Data.UpgradeSuggestions,
                        AvailableBillingIntervals = quotaResult.Data.AvailableBillingIntervals,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> RefundPointsAsync([NotNull] RefundPointsRequestDto requestDto)
        {
            try
            {
                var (featureCode, transactionType) = MapContentType(requestDto.ContentType);

                if (requestDto.PaidBy == SpendSource.SubscriptionQuota)
                {
                    if (requestDto.UserSubscriptionId is not long userSubscriptionId)
                    {
                        // Shouldn't happen - SpendPointsAsync always sets CurrentSubscriptionId alongside a
                        // SubscriptionQuota charge (see its doc comment) - but a caller passing this through from
                        // an older cached response, or one that dropped the field, must not silently no-op.
                        Logger.Value.LogWarning("RefundPointsAsync: SubscriptionQuota charge with no UserSubscriptionId to refund (UserId {UserId}, IdentifierId {IdentifierId})", requestDto.UserId, requestDto.IdentifierId);
                        return new(OperationResult.NotValid) { Data = false };
                    }

                    var refundResult = await subscriptionQuotaService.Value.RefundQuotaAsync(new()
                    {
                        UserId = requestDto.UserId,
                        UserSubscriptionId = userSubscriptionId,
                        FeatureCode = featureCode,
                        Amount = requestDto.QuotaAmount,
                        IdentifierId = requestDto.IdentifierId,
                    });
                    return new(refundResult.OperationResult) { Data = refundResult.Data > 0, Errors = refundResult.Errors };
                }

                var transactionRequest = new CreateTransactionRequestDto
                {
                    UserId = requestDto.UserId,
                    Points = requestDto.Points,
                    Description = $"Refund - Undelivered Content - {requestDto.ContentType.Name}",
                    IdentifierId = requestDto.IdentifierId,
                    TransactionType = transactionType,
                };
                var result = await transactionService.Value.IncreaseBalanceAsync(transactionRequest);

                return new(result.OperationResult) { Errors = result.Errors, Data = result.Data > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        // Hardcoded, provably-correct mapping - every ContentType member is listed explicitly.
        // ContentType.Test (the fallback) is used exclusively by the unrelated games/spends endpoint.
        /// <summary>
        /// The paywall message for why the plan didn't cover a charge. Plain text, not the resx: service resx strings don't
        /// resolve at runtime today (the key itself is shown), and this one is what a customer reads.
        /// </summary>
        private static string RefusalMessage(QuotaFailureReason? reason) => reason switch
        {
            _ when reason == QuotaFailureReason.QuotaExhausted => "You've used your plan's allowance for this. Upgrade for more, or wait for it to refill when your plan renews.",
            _ when reason == QuotaFailureReason.FeatureNotInPlan => "Your plan doesn't include this. Upgrade to unlock it.",
            _ => "This needs a plan. Pick one to unlock it.",
        };

        private static (string FeatureCode, TransactionType TransactionType) MapContentType(ContentType contentType) => contentType switch
        {
            _ when contentType == ContentType.PastPaper => (FeatureCodes.PastpaperDownload, TransactionType.DownloadPastPaper),
            _ when contentType == ContentType.Multimedia => (FeatureCodes.MultimediaDownload, TransactionType.DownloadMultimedia),
            _ when contentType == ContentType.Exam => (FeatureCodes.ExamDownload, TransactionType.DownloadExam),
            _ when contentType == ContentType.ExamAnalysis => (FeatureCodes.ExamAnalysis, TransactionType.AnalyzeExam),
            _ when contentType == ContentType.PracticeTheme => (FeatureCodes.PracticeTheme, TransactionType.BuyPracticeTheme),
            _ => (FeatureCodes.TestDownload, TransactionType.DownloadTest),
        };

        public async Task<ResultData<TestTimeResponseDto>> TestTimeAsync([NotNull] TestTimeRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<TestSubmission>();
                var exists = await repository.AnyAsync(t => t.UserId == requestDto.UserId && t.TestId == requestDto.TestId);
                if (exists)
                {
                    return new(OperationResult.Duplicate) { Errors = [new Error { Message = Localizer.Value["DuplicateTestSubmission"] }] };
                }

                var valid = await examSource.Value.ValidateTestAsync(requestDto);
                if (valid.OperationResult is not OperationResult.Succeeded)
                {
                    return new(valid.OperationResult) { Errors = valid.Errors };
                }

                using var trn = uow.CreateTransactionScope();

                TestSubmission testSubmission = new()
                {
                    CreationDate = DateTimeOffset.UtcNow,
                    IsCorrect = valid.Data,
                    SubmissionId = requestDto.SubmissionId,
                    TestId = requestDto.TestId,
                    UserId = requestDto.UserId,
                };
                repository.Add(testSubmission);
                _ = await uow.SaveChangesAsync();

                var points = 0L;
                if (valid.Data)
                {
                    var pointsValue = await applicationSettingsService.Value.GetSettingAsync<long>(nameof(ApplicationSettingsDto.TestTimeCorrectSubmissionPoints));
                    if (pointsValue.Data > 0)
                    {
                        points = pointsValue.Data;
                        _ = await transactionService.Value.IncreaseBalanceAsync(new()
                        {
                            UserId = requestDto.UserId,
                            Points = points,
                            Description = "TestTime Correct Submission",
                            IdentifierId = testSubmission.Id,
                            TransactionType = TransactionType.CorrectTestTimeSubmission,
                        });
                    }
                }
                trn.Complete();
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        IsCorrect = valid.Data,
                        Points = points,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<long?>> EndExamAsync(long userId, [NotNull] ExamEndRequestDto requestDto, int? timeSpentSeconds)
        {
            // Submitting is a write: it goes to whichever side owns exam writes (gama-api until exams are switched).
            requestDto.UserId ??= userId;
            var ended = await examSource.Value.EndExamAsync(requestDto);
            if (ended.OperationResult is not OperationResult.Succeeded || ended.Data is not { } resultId)
            {
                return ended;
            }

            // Once per finished exam: a review reminder, sent later only if they haven't reviewed it by then.
            var examId = requestDto.ExamId;
            jobScheduler.Value.Schedule<INudgeService>(t => t.SendExamReviewNudgeAsync(userId, examId), ExamReviewReminderDelay);

            try
            {
                // The result is read now (one server-to-server call) so the exam is recorded and paid even if the student never
                // opens the result page; the result page then finds it recorded.
                var detail = await examSource.Value.GetExamResultDetailAsync(new() { ExamId = resultId, UserId = userId, SecretKey = requestDto.SecretKey });
                if (detail.Data is { Stats.Total: > 0 } result)
                {
                    var spent = ExamTiming.FromStudent(timeSpentSeconds, ExamTiming.ParseWhole(result.ExamTime));
                    _ = await RecordExamSubmissionAsync(userId, resultId, result, spent);
                }
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
            }

            return ended;
        }

        public async Task<ResultData<ExamPointsResponseDto>> RecordExamSubmissionAsync(long userId, long examId, [NotNull] ExamResultDetailResponseDto result, int? timeSpentSeconds)
        {
            try
            {
                // examId is the result's id, which is the attempt's: the attempt itself says whether its points were given.
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var attempt = await uow.GetRepository<ExamAttempt>().GetManyQueryable(t => t.Id == examId && t.UserId == userId, tracking: true).FirstOrDefaultAsync();
                if (attempt is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new Error { Message = "No such exam result." }] };
                }

                if (attempt.PointsDate is not null)
                {
                    return DuplicateExamSubmission();
                }

                var stats = result.Stats;
                using var trn = uow.CreateTransactionScope();

                // PointsDate is a concurrency token: of two requests recording the attempt together, only one saves it.
                attempt.PointsDate = DateTimeOffset.UtcNow;
                attempt.TimeSpentSeconds = timeSpentSeconds;
                _ = await uow.SaveChangesAsync();

                // XP rewards effort: right answers earn, wrong ones cost nothing (they used to take a third of a point each), and
                // beating your own best score on this exam earns a bonus. See docs/business/leaderboard.md, "Earning XP".
                var correctPointsValue = await applicationSettingsService.Value.GetSettingAsync<long>(nameof(ApplicationSettingsDto.ExamCorrectTestSubmissionPoints));
                var total = stats.Valid * correctPointsValue.Data;
                if (await BeatsBestAsync(uow, userId, attempt, stats.Percent))
                {
                    total += XpRules.BeatYourBestBonus;
                }

                if (total > 0)
                {
                    _ = await transactionService.Value.IncreaseBalanceAsync(new()
                    {
                        UserId = userId,
                        Points = total,
                        Description = "Exam Submission",
                        IdentifierId = attempt.Id,
                        TransactionType = TransactionType.CorrectExamSubmission,
                    });
                }

                trn.Complete();
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Id = attempt.Id,
                        Points = total,
                    },
                };
            }
            catch (DbUpdateConcurrencyException)
            {
                // The same result recorded twice at once: the other request saved it and gave the points.
                return DuplicateExamSubmission();
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        private ResultData<ExamPointsResponseDto> DuplicateExamSubmission() =>
            new(OperationResult.Duplicate) { Errors = [new Error { Message = Localizer.Value["DuplicateExamSubmission"] }] };
    }
}
