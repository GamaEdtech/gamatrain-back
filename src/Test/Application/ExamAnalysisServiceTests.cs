namespace GamaEdtech.Test.Application
{
    using System.Diagnostics.CodeAnalysis;
    using System.Reflection;
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.ContentPurchase;
    using GamaEdtech.Data.Dto.ExamAnalysis;
    using GamaEdtech.Data.Dto.Game;
    using GamaEdtech.Data.Dto.Provider.Ai;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.EntityFramework.Context;
    using GamaEdtech.Infrastructure.Interface;
    using GamaEdtech.Presentation.Api.Controllers;

    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Mvc;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    public sealed class ExamAnalysisServiceTests : IDisposable
    {
        private const long ExamId = 4001;
        private const long UserId = 71;
        private const string SecretKey = "legacy-token";

        private readonly TestApplicationDBContext context;
        private readonly FakeContentPurchaseService contentPurchaseService = new();
        private readonly FakeApplicationSettingsService applicationSettingsService = new();
        private readonly FakeAiService aiService = new();
        private readonly FakeGameService gameService = new();
        private readonly IExamSource coreProvider;
        private readonly CoreProviderProxy coreProviderProxy;
        private readonly ServiceProvider serviceProvider;

        public ExamAnalysisServiceTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");

            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EnableAudit"] = bool.FalseString,
            }).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<TestApplicationDBContext>();
            _ = services.AddSingleton<IEntityContext>(provider => provider.GetRequiredService<TestApplicationDBContext>());
            _ = services.AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>));
            _ = services.AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();

            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<TestApplicationDBContext>();
            coreProvider = DispatchProxy.Create<IExamSource, CoreProviderProxy>();
            coreProviderProxy = (CoreProviderProxy)coreProvider;
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
            GC.SuppressFinalize(this);
        }

        [Fact]
        public async Task CompletedAnalysisIsReturnedWithoutCoreChargeOrAiCalls()
        {
            _ = await AddAnalysisAsync("existing result");

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal("existing result", result.Data!.Analysis!.Result);
            Assert.Null(result.Data.Charge);
            Assert.Equal(0, coreProviderProxy.GetExamResultDetailCalls);
            Assert.Equal(0, contentPurchaseService.ChargeCalls);
            Assert.Equal(0, aiService.Calls);
        }

        [Fact]
        public async Task SuccessfulChargeGeneratesAndStoresAnalysisThenCompletesPurchase()
        {
            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal("AI analysis", result.Data!.Analysis!.Result);
            Assert.NotNull(result.Data.Charge);
            Assert.Equal(1, contentPurchaseService.ChargeCalls);
            Assert.Equal(1, aiService.Calls);
            Assert.Equal(1, contentPurchaseService.CompleteCalls);
            Assert.Equal(0, contentPurchaseService.RefundCalls);
            Assert.Equal(UserId, contentPurchaseService.LastChargeRequest!.UserId);
            Assert.Equal(ExamId, contentPurchaseService.LastChargeRequest.ContentId);
            Assert.Equal(ApplicationSettingsDto.DefaultExamAnalysisPoints, contentPurchaseService.LastChargeRequest.Points);
            Assert.Equal(PurchasableContentType.ExamAnalysis, contentPurchaseService.LastChargeRequest.ContentType);
            Assert.Equal(ContentType.ExamAnalysis, contentPurchaseService.LastChargeRequest.SpendContentType);

            var analysis = Assert.Single(await context.Set<ExamAnalysis>().ToListAsync());
            Assert.Equal("AI analysis", analysis.Result);
        }

        [Fact]
        public async Task SubscriptionQuotaChargeIsReturnedWithTheGeneratedAnalysis()
        {
            contentPurchaseService.ChargeResult = new(OperationResult.Succeeded)
            {
                Data = new()
                {
                    Points = ApplicationSettingsDto.DefaultExamAnalysisPoints,
                    Spend = new() { Spent = true, PaidBy = SpendSource.SubscriptionQuota, RemainingQuota = 4 },
                },
            };

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal(SpendSource.SubscriptionQuota, result.Data!.Charge!.PaidBy);
            Assert.Equal(4, result.Data.Charge.RemainingQuota);
            Assert.Equal("AI analysis", result.Data.Analysis!.Result);
        }

        [Fact]
        public async Task RefusedChargeDoesNotCallAiOrCreateAnalysis()
        {
            contentPurchaseService.ChargeResult = new(OperationResult.Failed)
            {
                Errors = [new() { Message = "Insufficient balance" },],
                Data = new() { Points = ApplicationSettingsDto.DefaultExamAnalysisPoints, Refused = new() { Spent = false } },
            };

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.NotNull(result.Data!.Charge);
            Assert.Null(result.Data.Analysis);
            Assert.Equal(0, aiService.Calls);
            Assert.Empty(await context.Set<ExamAnalysis>().ToListAsync());
            Assert.Equal(0, contentPurchaseService.CompleteCalls);
        }

        [Fact]
        public async Task AiFailureRefundsTheChargeAndDoesNotCreateAnalysis()
        {
            aiService.CompletionResult = new(OperationResult.Failed)
            {
                Errors = [new() { Message = "AI failed" },],
            };

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Equal(1, contentPurchaseService.RefundCalls);
            Assert.Equal(0, contentPurchaseService.CompleteCalls);
            Assert.Empty(await context.Set<ExamAnalysis>().ToListAsync());
        }

        [Fact]
        public async Task PurchaseCompletionExceptionRefundsAndDoesNotStoreAnalysis()
        {
            contentPurchaseService.CompleteException = new InvalidOperationException("Purchase completion failed");

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Equal(1, contentPurchaseService.CompleteCalls);
            Assert.Equal(1, contentPurchaseService.RefundCalls);
            Assert.Empty(await context.Set<ExamAnalysis>().ToListAsync());
        }

        [Fact]
        public async Task SaveFailureAfterCompletedPurchaseIsNotRefundedAndCanBeRetriedForFree()
        {
            context.FailOnSave = true;

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Equal(1, contentPurchaseService.CompleteCalls);
            Assert.Equal(0, contentPurchaseService.RefundCalls);
        }

        [Fact]
        public async Task InvalidOrInaccessibleExamIsRejectedBeforeCharging()
        {
            coreProviderProxy.ExamResult = new(OperationResult.NotFound)
            {
                Errors = [new() { Message = "Exam result not found" },],
            };

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.NotFound, result.OperationResult);
            Assert.Equal(1, coreProviderProxy.GetExamResultDetailCalls);
            Assert.Equal(0, contentPurchaseService.ChargeCalls);
            Assert.Equal(0, aiService.Calls);
        }

        [Fact]
        public async Task ConfiguredPriceIsUsedForChargeAndStoredAnalysis()
        {
            const long configuredPoints = 250;
            applicationSettingsService.SettingsResult = new(OperationResult.Succeeded)
            {
                Data = new() { ExamAnalysisPoints = configuredPoints },
            };

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal(configuredPoints, contentPurchaseService.LastChargeRequest!.Points);
            Assert.Equal(configuredPoints, result.Data!.Analysis!.Points);
            Assert.Equal(configuredPoints, (await context.Set<ExamAnalysis>().SingleAsync()).Points);
        }

        [Fact]
        public async Task SettingsFailureIsReturnedBeforeCharging()
        {
            applicationSettingsService.SettingsResult = new(OperationResult.Failed)
            {
                Errors = [new() { Message = "Settings unavailable" },],
            };

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Equal("Settings unavailable", Assert.Single(result.Errors!).Message);
            Assert.Equal(0, contentPurchaseService.ChargeCalls);
            Assert.Equal(0, aiService.Calls);
        }

        [Fact]
        public async Task PromptContainsVerifiedResultAndQuestionAnswers()
        {
            _ = await CreateService().PrepareAsync(Request());

            Assert.Contains("Score percentage: 100%", aiService.LastRequest!.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Student's first name: Sara", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Title: Arithmetic", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Time allowed (minutes): 45", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Time the student took: 12 min 5 s", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Rank among all participants: 3 of 120", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Topics: Addition", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Add the numbers. 2 + 2 = ?", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("B) 4", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Student answer: B", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Correct answer: B", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Result: Correct", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.DoesNotContain("<p>", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
            Assert.Contains("Return only plain text", aiService.LastRequest.SystemPrompt, StringComparison.Ordinal);
            Assert.Contains("other exams on Gamatrain", aiService.LastRequest.SystemPrompt, StringComparison.Ordinal);
            Assert.DoesNotContain("Gamma", aiService.LastRequest.SystemPrompt, StringComparison.Ordinal);
            Assert.DoesNotContain("Example", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ResultWithoutQuestionsIsRejectedBeforeCharging()
        {
            coreProviderProxy.ExamResult.Data!.Questions = [];

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal(OperationResult.NotValid, result.OperationResult);
            Assert.Equal("ExamAnalysisResultUnavailable", Assert.Single(result.Errors!).Message);
            Assert.Equal(0, contentPurchaseService.ChargeCalls);
            Assert.Equal(0, aiService.Calls);
        }

        [Theory]
        [InlineData('A', "Result: Wrong")]
        [InlineData(null, "Result: No answer")]
        public async Task PromptMarksEachQuestionWrongOrUnanswered(char? studentOption, string expected)
        {
            coreProviderProxy.ExamResult.Data!.Questions[0].StudentOption = studentOption;

            _ = await CreateService().PrepareAsync(Request());

            Assert.Contains(expected, aiService.LastRequest!.UserPrompt, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("descriptive")]
        [InlineData(null)]
        public async Task DescriptiveQuestionIsLabelledWithoutChoices(string? type)
        {
            var question = coreProviderProxy.ExamResult.Data!.Questions[0];
            question.Type = type;
            question.Options = type is null ? [new(null, null), new(null, null), new(null, null), new(null, null)] : question.Options;

            _ = await CreateService().PrepareAsync(Request());

            Assert.Contains("(Descriptive question, not auto-graded)", aiService.LastRequest!.UserPrompt, StringComparison.Ordinal);
            Assert.DoesNotContain("Choices:", aiService.LastRequest.UserPrompt, StringComparison.Ordinal);
        }

        [Fact]
        public async Task StatusReturnsTheSavedAnalysisAsFree()
        {
            _ = await AddAnalysisAsync("existing result");

            var result = await CreateService().GetStatusAsync(UserId, ExamId);

            Assert.Equal("existing result", result.Data!.Analysis!.Result);
            Assert.True(result.Data.Purchased);
            Assert.Equal(0, result.Data.Points);
            Assert.Equal(0, contentPurchaseService.ChargeCalls);
            Assert.Equal(0, coreProviderProxy.GetExamResultDetailCalls);
        }

        [Fact]
        public async Task StatusWithoutAnalysisReturnsThePriceWithoutCharging()
        {
            applicationSettingsService.SettingsResult = new(OperationResult.Succeeded) { Data = new() { ExamAnalysisPoints = 250 } };

            var result = await CreateService().GetStatusAsync(UserId, ExamId);

            Assert.Null(result.Data!.Analysis);
            Assert.False(result.Data.Purchased);
            Assert.Equal(250, result.Data.Points);
            Assert.Equal(0, contentPurchaseService.ChargeCalls);
            Assert.Equal(0, aiService.Calls);
        }

        [Fact]
        public async Task StatusOfAPaidAnalysisThatWasNotSavedIsFree()
        {
            contentPurchaseService.PurchasedVariants = new(OperationResult.Succeeded) { Data = [string.Empty] };

            var result = await CreateService().GetStatusAsync(UserId, ExamId);

            Assert.Null(result.Data!.Analysis);
            Assert.True(result.Data.Purchased);
            Assert.Equal(0, result.Data.Points);
        }

        [Fact]
        public async Task ResultPagePassesGamaApiResultThroughWithTheAnalysisAttached()
        {
            _ = await AddAnalysisAsync("existing result");

            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.True(result.Data!.Result!["insightService"]!.GetValue<bool>());
            Assert.Equal("existing result", result.Data.Analysis!.Analysis!.Result);
            Assert.Equal(0, contentPurchaseService.ChargeCalls);
            Assert.Equal(0, aiService.Calls);
        }

        [Fact]
        public async Task ResultProxyRecordsTheExamAndItsPoints()
        {
            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            var (userId, examId, detail) = Assert.Single(gameService.Recorded);
            Assert.Equal((UserId, ExamId, 15, "Algebra"), (userId, examId, detail.Stats.Valid, detail.ExamTitle));
        }

        [Fact]
        public async Task ResultProxyShowsTheRecordedTimeInsteadOfGamaApis()
        {
            coreProviderProxy.ResultPage = new(OperationResult.Succeeded) { Data = ResultPageWithTime("28290") };
            _ = context.Set<ExamSubmission>().Add(new() { UserId = UserId, ExamId = ExamId, CreationDate = DateTimeOffset.UtcNow, Valid = 15, TimeTakenSeconds = 3090 });
            _ = await context.SaveChangesAsync();

            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            var userData = result.Data!.Result!["userData"]!.AsObject();
            Assert.Equal("3090", userData["submit_time"]!.GetValue<string>());
            Assert.False(userData.ContainsKey("submit_time_seconds"));
        }

        [Fact]
        public async Task ResultProxyDropsAnUnbelievableTimeRatherThanShowItWrong()
        {
            coreProviderProxy.ResultPage = new(OperationResult.Succeeded) { Data = ResultPageWithTime("28290") };

            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            var userData = result.Data!.Result!["userData"]!.AsObject();
            Assert.False(userData.ContainsKey("submit_time"));
            Assert.False(userData.ContainsKey("submit_time_seconds"));
        }

        private static System.Text.Json.Nodes.JsonObject ResultPageWithTime(string submitTime) => new()
        {
            ["answerStats"] = new System.Text.Json.Nodes.JsonObject { ["total"] = new System.Text.Json.Nodes.JsonObject { ["num"] = 1 } },
            ["userData"] = new System.Text.Json.Nodes.JsonObject { ["submit_time"] = submitTime, ["submit_time_seconds"] = "7 hours" },
        };

        [Fact]
        public async Task ResultProxyRecordsNothingForAnUnreadableResultAndStillShowsIt()
        {
            coreProviderProxy.PageDetail = null;

            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Empty(gameService.Recorded);
        }

        [Fact]
        public async Task ResultProxyStillShowsTheResultWhenRecordingFails()
        {
            gameService.Throw = true;

            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.NotNull(result.Data!.Result);
        }

        [Fact]
        public async Task ResultPageFailsWhenGamaApiRefusesTheResult()
        {
            coreProviderProxy.ResultPage = new(OperationResult.Failed) { Errors = [new() { Message = "Access denied" },] };

            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Equal("Access denied", Assert.Single(result.Errors!).Message);
            Assert.Null(result.Data);
        }

        [Fact]
        public async Task ResultPageStillShowsTheResultWhenTheAnalysisStatusFails()
        {
            applicationSettingsService.SettingsResult = new(OperationResult.Failed) { Errors = [new() { Message = "Settings unavailable" },] };

            var result = await CreateService().GetResultPageAsync(UserId, ExamId, SecretKey);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.NotNull(result.Data!.Result);
            Assert.Null(result.Data.Analysis);
        }

        [Fact]
        public void ResultPageIsAnAuthenticatedGetUnderExams()
        {
            var action = typeof(ExamsController).GetMethod(nameof(ExamsController.GetExamResult))!;

            Assert.Equal("{id:long}/result", action.GetCustomAttribute<HttpGetAttribute>()!.Template);
            Assert.Null(action.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>());
        }

        [Fact]
        public async Task AiHtmlIsSanitizedBeforeItIsStored()
        {
            aiService.CompletionResult = new(OperationResult.Succeeded)
            {
                Data = new() { Content = "<script>alert('x')</script><b>Good work!</b>" },
            };

            var result = await CreateService().PrepareAsync(Request());

            Assert.Equal("Good work!", result.Data!.Analysis!.Result);
            Assert.Equal("Good work!", (await context.Set<ExamAnalysis>().SingleAsync()).Result);
        }

        [Fact]
        public void AnalysisIsAnAuthenticatedPostUnderExamsThatTakesOnlyTheExamId()
        {
            var action = typeof(ExamsController).GetMethod(nameof(ExamsController.AnalyzeExam))!;
            var route = action.GetCustomAttribute<HttpPostAttribute>();
            var parameter = Assert.Single(action.GetParameters());

            Assert.NotNull(typeof(ExamsController).GetCustomAttribute<PermissionAttribute>());
            Assert.Null(action.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>());
            Assert.Equal("{id:long}/analysis", route!.Template);
            Assert.Equal(typeof(long), parameter.ParameterType);
            Assert.NotNull(parameter.GetCustomAttribute<FromRouteAttribute>());
        }

        [Fact]
        public void ExamAnalysisUsesItsOwnSubscriptionFeatureAndTransactionType()
        {
            var method = typeof(GameService).GetMethod("MapContentType", BindingFlags.NonPublic | BindingFlags.Static);

            var mapping = Assert.IsType<ValueTuple<string, TransactionType>>(method!.Invoke(null, [ContentType.ExamAnalysis]));

            Assert.Equal(FeatureCodes.ExamAnalysis, mapping.Item1);
            Assert.Equal(TransactionType.AnalyzeExam, mapping.Item2);
        }

        private ExamAnalysisService CreateService() => new(
            new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
            new(() => new KeyLocalizer()),
            new(() => NullLogger<ExamAnalysisService>.Instance),
            new(() => contentPurchaseService),
            new(() => coreProvider),
            new(() => aiService),
            new(() => applicationSettingsService),
            new(() => gameService));

        private static PrepareExamAnalysisRequestDto Request() => new()
        {
            UserId = UserId,
            ExamId = ExamId,
            SecretKey = SecretKey,
        };

        private async Task<ExamAnalysis> AddAnalysisAsync(string result)
        {
            var analysis = new ExamAnalysis
            {
                UserId = UserId,
                ExamId = ExamId,
                Result = result,
                Points = ApplicationSettingsDto.DefaultExamAnalysisPoints,
                CreationDate = DateTimeOffset.UtcNow,
            };
            _ = context.Set<ExamAnalysis>().Add(analysis);
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            return analysis;
        }

        private sealed class FakeContentPurchaseService : IContentPurchaseService
        {
            public ResultData<ContentChargeResponseDto> ChargeResult { get; set; } = new(OperationResult.Succeeded)
            {
                Data = new()
                {
                    Points = ApplicationSettingsDto.DefaultExamAnalysisPoints,
                    Spend = new() { Spent = true, PaidBy = SpendSource.Points },
                },
            };
            public Exception? CompleteException { get; set; }
            public ContentPurchaseRequestDto? LastChargeRequest { get; private set; }
            public int ChargeCalls { get; private set; }
            public int CompleteCalls { get; private set; }
            public int RefundCalls { get; private set; }

            public Task<ResultData<ContentChargeResponseDto>> ChargeAsync([NotNull] ContentPurchaseRequestDto requestDto)
            {
                ChargeCalls++;
                LastChargeRequest = requestDto;
                return Task.FromResult(ChargeResult);
            }

            public Task CompletePurchaseAsync([NotNull] ContentPurchaseRequestDto requestDto, [NotNull] ContentChargeResponseDto charge)
            {
                CompleteCalls++;
                return CompleteException is null ? Task.CompletedTask : Task.FromException(CompleteException);
            }

            public Task RefundAsync([NotNull] ContentPurchaseRequestDto requestDto, [NotNull] ContentChargeResponseDto charge)
            {
                RefundCalls++;
                return Task.CompletedTask;
            }

            public ResultData<IReadOnlyCollection<string>> PurchasedVariants { get; set; } = new(OperationResult.Succeeded) { Data = [] };

            public Task<ResultData<IReadOnlyCollection<string>>> GetPurchasedVariantsAsync(long userId,
                PurchasableContentType contentType, long contentId) => Task.FromResult(PurchasedVariants);
        }

        private sealed class FakeApplicationSettingsService : IApplicationSettingsService
        {
            public ResultData<ApplicationSettingsDto> SettingsResult { get; set; } = new(OperationResult.Succeeded)
            {
                Data = new(),
            };

            public Task<ResultData<ApplicationSettingsDto>> GetApplicationSettingsAsync() => Task.FromResult(SettingsResult);

            public Task<ResultData<T?>> GetSettingAsync<T>(string key) => throw new NotSupportedException();

            public Task<ResultData<bool>> ModifyApplicationSettingsAsync(ApplicationSettingsDto settingsDto) => throw new NotSupportedException();

            public Task<ResultData<bool>> SetSettingAsync(string key, string? value) => throw new NotSupportedException();
        }

        private sealed class FakeAiService : IAiService
        {
            public ResultData<ChatCompletionResponseDto> CompletionResult { get; set; } = new(OperationResult.Succeeded)
            {
                Data = new() { Content = "AI analysis" },
            };

            public int Calls { get; private set; }
            public ChatCompletionRequestDto? LastRequest { get; private set; }

            public Task<ResultData<ChatCompletionResponseDto>> CompleteAsync([NotNull] ChatCompletionRequestDto requestDto)
            {
                Calls++;
                LastRequest = requestDto;
                return Task.FromResult(CompletionResult);
            }
        }

        private sealed class KeyLocalizer : IStringLocalizer<ExamAnalysisService>
        {
            public LocalizedString this[string name] => new(name, name);
            public LocalizedString this[string name, params object[] arguments] => new(name, name);
            public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
        }

        public sealed class FakeGameService : IGameService
        {
            private readonly List<(long UserId, long ExamId, ExamResultDetailResponseDto Result)> recorded = [];

            public IReadOnlyList<(long UserId, long ExamId, ExamResultDetailResponseDto Result)> Recorded => recorded;

            public bool Throw { get; set; }

            public Task<ResultData<ExamPointsResponseDto>> RecordExamSubmissionAsync(long userId, long examId, [NotNull] ExamResultDetailResponseDto result, int? timeSpentSeconds)
            {
                if (Throw)
                {
                    throw new InvalidOperationException("Recording failed");
                }

                recorded.Add((userId, examId, result));
                return Task.FromResult<ResultData<ExamPointsResponseDto>>(new(OperationResult.Succeeded) { Data = new() { Id = 1, Points = 10 } });
            }

            public Task<ResultData<long?>> EndExamAsync(long userId, [NotNull] Data.Dto.Exam.ExamEndRequestDto requestDto, int? timeSpentSeconds) => throw new NotSupportedException();

            public Task<ResultData<IEnumerable<CoinDto>>> EasterEggFortuneWheelAsync() => throw new NotSupportedException();

            public Task<ResultData<long>> EasterEggPointsAsync([NotNull] EasterEggPointsRequestDto requestDto) => throw new NotSupportedException();

            public Task<ResultData<SpendPointsResponseDto>> SpendPointsAsync([NotNull] SpendPointsRequestDto requestDto) => throw new NotSupportedException();

            public Task<ResultData<bool>> RefundPointsAsync([NotNull] RefundPointsRequestDto requestDto) => throw new NotSupportedException();

            public Task<ResultData<TestTimeResponseDto>> TestTimeAsync([NotNull] TestTimeRequestDto requestDto) => throw new NotSupportedException();
        }

        public class CoreProviderProxy : DispatchProxy
        {
            public ResultData<ExamResultDetailResponseDto> ExamResult { get; set; } = new(OperationResult.Succeeded)
            {
                Data = new()
                {
                    Stats = new() { Total = 1, Valid = 1, Percent = 100 },
                    StudentFirstName = "Sara",
                    ExamTitle = "Arithmetic",
                    ExamTime = "45",
                    TimeTakenSeconds = 725,
                    Ranks = [new("total", 3, 120)],
                    Questions =
                    [
                        new()
                        {
                            Question = "<p>Add the numbers.</p><p>2 + 2 = ?</p>",
                            Type = "fourchoice",
                            Options = [new("3", null), new("<p>4</p>", null), new("5", null), new("6", null)],
                            CorrectOption = 'B',
                            StudentOption = 'B',
                            Topics = "Addition",
                        },
                    ],
                },
            };

            public ResultData<JsonObject> ResultPage { get; set; } = new(OperationResult.Succeeded)
            {
                Data = new() { ["answerStats"] = new JsonObject { ["total"] = new JsonObject { ["num"] = 1 } }, ["insightService"] = true },
            };

            public int GetExamResultDetailCalls { get; private set; }

            /// <summary>What <see cref="IExamSource.ReadExamResultDetail"/> reads from the result page.</summary>
            public ExamResultDetailResponseDto? PageDetail { get; set; } = new() { Stats = new() { Total = 20, Valid = 15, Invalid = 3, NoAnswer = 2, Percent = 72.5 }, ExamTitle = "Algebra" };

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                if (targetMethod?.Name == nameof(IExamSource.GetExamResultPageAsync))
                {
                    return Task.FromResult(ResultPage);
                }

                if (targetMethod?.Name == nameof(IExamSource.ReadExamResultDetail))
                {
                    return PageDetail;
                }

                if (targetMethod?.Name == nameof(IExamSource.GetExamResultDetailAsync))
                {
                    GetExamResultDetailCalls++;
                    return Task.FromResult(ExamResult);
                }

                throw new NotSupportedException(targetMethod?.Name);
            }
        }

        public sealed class TestApplicationDBContext(IServiceProvider serviceProvider) : ApplicationDBContext(serviceProvider)
        {
            public bool FailOnSave { get; set; }

            /// <summary>When on, each lookup item a test saves also gets its curriculum row, as the curriculum copy made them, so
            /// fixtures written as lookup items still give the pages their titles (pages read the curriculum since 2026-12-02).</summary>
            public bool MirrorLookupsToCurriculum { get; set; }

            /// <summary>Thrown by the next async save only, as a database would for a lost race.</summary>
            public Exception? FailNextSaveWith { get; set; }

            public override int SaveChanges()
            {
                InputsFromCoreColumns();
                MirrorLookups();
                if (FailOnSave)
                {
                    throw new InvalidOperationException("Save failed");
                }

                var saved = base.SaveChanges();
                saved += LinkMirroredParents() ? base.SaveChanges() : 0;
                if (!Rekey())
                {
                    return saved;
                }

                InputsFromCoreColumns();
                return saved + base.SaveChanges();
            }

            public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                InputsFromCoreColumns();
                MirrorLookups();
                if (FailNextSaveWith is { } next)
                {
                    FailNextSaveWith = null;
                    throw next;
                }

                if (FailOnSave)
                {
                    throw new InvalidOperationException("Save failed");
                }

                var saved = await base.SaveChangesAsync(cancellationToken);
                saved += LinkMirroredParents() ? await base.SaveChangesAsync(cancellationToken) : 0;
                if (!Rekey())
                {
                    return saved;
                }

                InputsFromCoreColumns();
                return saved + await base.SaveChangesAsync(cancellationToken);
            }

            /// <summary>Content saved together with the lookup items it uses got no curriculum keys (the curriculum rows were made
            /// in the same save): it is saved again, so the context's save writes them, as it does for content saved later.</summary>
            /// <summary>
            /// Fixtures still give content its place in the old <c>Core*</c> columns: when one of those changes, the save gets it as
            /// the input the API's saves give (<c>PlaceInput</c>, <c>TopicsInput</c>, a file's <c>TypeInput</c>), which the context
            /// turns into the curriculum keys. Goes when the fixtures seed the curriculum keys directly.
            /// </summary>
            private void InputsFromCoreColumns()
            {
                bool Changed(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, params string[] fields) =>
                    entry.State == Microsoft.EntityFrameworkCore.EntityState.Added
                    || (entry.State == Microsoft.EntityFrameworkCore.EntityState.Modified && fields.Any(t => entry.Property(t).IsModified));
                string[] place = ["CoreBoardId", "CoreGradeId", "CoreSubjectId"];
                foreach (var entry in ChangeTracker.Entries().ToList())
                {
                    switch (entry.Entity)
                    {
                        case PastPaper paper when paper.PlaceInput is null && Changed(entry, [.. place, "CorePaperTypeId", "Variant"]):
                            paper.PlaceInput = new(paper.CoreBoardId, paper.CoreGradeId, paper.CoreSubjectId, paper.CorePaperTypeId, paper.Variant);
                            break;
                        case Tutorial tutorial when tutorial.PlaceInput is null && Changed(entry, place):
                            tutorial.PlaceInput = new(tutorial.CoreBoardId, tutorial.CoreGradeId, tutorial.CoreSubjectId);
                            break;
                        case Exam exam when exam.PlaceInput is null && Changed(entry, [.. place, "CoreExamTypeId"]):
                            exam.PlaceInput = new(exam.CoreBoardId, exam.CoreGradeId, exam.CoreSubjectId, ExamType: exam.CoreExamTypeId);
                            break;
                        case ExamQuestion question when question.PlaceInput is null && Changed(entry, place):
                            question.PlaceInput = new(question.CoreBoardId, question.CoreGradeId, question.CoreSubjectId);
                            break;
                        case PastPaperFile file when file.TypeInput is null && Changed(entry, "CoreTypeId"):
                            file.TypeInput = new(file.CoreTypeId);
                            break;
                        default:
                            break;
                    }

                    switch (entry.Entity)
                    {
                        case PastPaper paper when paper.TopicsInput is null && Changed(entry, "CoreTopicIds"):
                            paper.TopicsInput = new(paper.CoreTopicIds);
                            break;
                        case Tutorial tutorial when tutorial.TopicsInput is null && Changed(entry, "CoreTopicIds"):
                            tutorial.TopicsInput = new(tutorial.CoreTopicIds);
                            break;
                        case Exam exam when exam.TopicsInput is null && Changed(entry, "CoreTopicIds"):
                            exam.TopicsInput = new(exam.CoreTopicIds);
                            break;
                        case ExamQuestion question when question.TopicsInput is null && Changed(entry, "CoreTopicIds"):
                            question.TopicsInput = new(question.CoreTopicIds);
                            break;
                        default:
                            break;
                    }
                }
            }

            /// <summary>Saves the content again so the save writes its curriculum keys (for content seeded before the curriculum was
            /// copied).</summary>
            public void RekeyContent()
            {
                if (Rekey(force: true))
                {
                    InputsFromCoreColumns();
                    _ = base.SaveChanges();
                }
            }

            private bool Rekey(bool force = false)
            {
                if (!MirrorLookupsToCurriculum && !force)
                {
                    return false;
                }

                var changed = false;
                void Touch(object entity, params string[] fields)
                {
                    var entry = Entry(entity);
                    foreach (var field in fields)
                    {
                        entry.Property(field).IsModified = true;
                    }

                    changed = true;
                }

                foreach (var paper in Set<PastPaper>().Where(t => t.CurriculumSyllabusId == null && t.CoreSubjectId > 0).ToList())
                {
                    Touch(paper, nameof(PastPaper.CoreSubjectId), nameof(PastPaper.CoreTopicIds));
                }

                foreach (var tutorial in Set<Tutorial>().Where(t => t.CurriculumSyllabusId == null && t.CoreSubjectId > 0).ToList())
                {
                    Touch(tutorial, nameof(Tutorial.CoreSubjectId), nameof(Tutorial.CoreTopicIds));
                }

                foreach (var exam in Set<Exam>().Where(t => t.CurriculumSyllabusId == null && t.CoreSubjectId > 0).ToList())
                {
                    Touch(exam, nameof(Exam.CoreSubjectId), nameof(Exam.CoreTopicIds));
                }

                foreach (var question in Set<ExamQuestion>().Where(t => t.CurriculumSyllabusId == null && t.CoreSubjectId > 0).ToList())
                {
                    Touch(question, nameof(ExamQuestion.CoreSubjectId), nameof(ExamQuestion.CoreTopicIds));
                }

                foreach (var file in Set<PastPaperFile>().Where(t => t.CurriculumDocumentTypeId == null && t.CoreTypeId > 0).ToList())
                {
                    Touch(file, nameof(PastPaperFile.CoreTypeId));
                }

                return changed;
            }

            /// <summary>Puts the mirrored grades, subjects and topics under the rows of their lookup items' parents (a board, a
            /// "0,grade", a subject), once both are saved; the lists and the lesson tree follow those links.</summary>
            private bool LinkMirroredParents()
            {
                if (!MirrorLookupsToCurriculum)
                {
                    return false;
                }

                var parents = Set<LegacyTaxonomyItem>().AsNoTracking().Where(t => t.Kind == 2 || t.Kind == 4 || t.Kind == 6 || t.Kind == 11).ToDictionary(t => t.Id, t => t.Parent ?? string.Empty);
                int? Of<T>(int? legacyId, Func<T, int?> legacy, Func<T, int> id)
                    where T : class
                {
                    var parent = legacyId is int item && parents.TryGetValue(item, out var key) ? key.Split('+')[0].Split(',')[^1] : null;
                    return int.TryParse(parent, System.Globalization.CultureInfo.InvariantCulture, out var parentId)
                        ? Set<T>().AsEnumerable().Where(t => legacy(t) == parentId).Select(t => (int?)id(t)).FirstOrDefault()
                        : null;
                }

                var changed = false;
                foreach (var grade in Set<Domain.Entity.Curriculum.CurriculumQualification>().Where(t => t.BoardId == 0).ToList())
                {
                    if (Of<Domain.Entity.Curriculum.CurriculumBoard>(grade.LegacyId, t => t.LegacyId, t => t.Id) is int board)
                    {
                        (grade.BoardId, changed) = (board, true);
                    }
                }

                foreach (var subject in Set<Domain.Entity.Curriculum.CurriculumSyllabus>().Where(t => t.QualificationId == 0).ToList())
                {
                    if (Of<Domain.Entity.Curriculum.CurriculumQualification>(subject.LegacyId, t => t.LegacyId, t => t.Id) is int grade)
                    {
                        (subject.QualificationId, changed) = (grade, true);
                    }
                }

                foreach (var topic in Set<Domain.Entity.Curriculum.CurriculumTopic>().Where(t => t.SyllabusId == 0).ToList())
                {
                    if (Of<Domain.Entity.Curriculum.CurriculumSyllabus>(topic.LegacyId, t => t.LegacyId, t => t.Id) is int subject)
                    {
                        (topic.SyllabusId, changed) = (subject, true);
                    }
                }

                // A paper type goes under a syllabus of its board; a resource type is offered by each of its boards.
                foreach (var paper in Set<Domain.Entity.Curriculum.CurriculumPaper>().Where(t => t.SyllabusId == 0).ToList())
                {
                    var board = Of<Domain.Entity.Curriculum.CurriculumBoard>(paper.LegacyId, t => t.LegacyId, t => t.Id);
                    var syllabus = board is null ? null : (from q in Set<Domain.Entity.Curriculum.CurriculumQualification>().AsEnumerable()
                                                           where q.BoardId == board
                                                           join y in Set<Domain.Entity.Curriculum.CurriculumSyllabus>().AsEnumerable() on q.Id equals y.QualificationId
                                                           orderby y.Id
                                                           select (int?)y.Id).FirstOrDefault();
                    if (syllabus is int id)
                    {
                        (paper.SyllabusId, changed) = (id, true);
                    }
                }

                var offered = Set<Domain.Entity.Curriculum.CurriculumBoardResourceType>().AsEnumerable().Select(t => (t.BoardId, t.ResourceTypeId)).ToHashSet();
                foreach (var resource in Set<Domain.Entity.Curriculum.CurriculumResourceType>().Where(t => t.LegacyId != null).ToList())
                {
                    foreach (var key in parents.GetValueOrDefault(resource.LegacyId!.Value, string.Empty).Split('+', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var board = int.TryParse(key, System.Globalization.CultureInfo.InvariantCulture, out var legacy)
                            ? Set<Domain.Entity.Curriculum.CurriculumBoard>().AsEnumerable().FirstOrDefault(t => t.LegacyId == legacy)?.Id
                            : null;
                        if (board is int boardId && offered.Add((boardId, resource.Id)))
                        {
                            _ = Set<Domain.Entity.Curriculum.CurriculumBoardResourceType>().Add(new() { BoardId = boardId, ResourceTypeId = resource.Id });
                            changed = true;
                        }
                    }
                }

                return changed;
            }

            private void MirrorLookups()
            {
                if (!MirrorLookupsToCurriculum)
                {
                    return;
                }

                var now = DateTimeOffset.UtcNow;
                foreach (var item in ChangeTracker.Entries<LegacyTaxonomyItem>().Where(t => t.State == Microsoft.EntityFrameworkCore.EntityState.Added).Select(t => t.Entity).ToList())
                {
                    var title = item.Title?.Trim() ?? string.Empty;
                    var slug = $"item-{item.Id}";
                    switch (item.Kind)
                    {
                        case 1:
                            _ = Set<Domain.Entity.Curriculum.CurriculumBoard>().Add(new() { LegacyId = item.Id, Name = title, Slug = slug, ListOrder = item.ListOrder, CreationDate = now });
                            break;
                        case 2:
                            _ = Set<Domain.Entity.Curriculum.CurriculumQualification>().Add(new() { LegacyId = item.Id, Name = title, Slug = slug, ListOrder = item.ListOrder, CreationDate = now });
                            break;
                        case 4:
                            // "Physics (0625)" is the name and the code, as the copy split them.
                            var open = title.EndsWith(')') ? title.LastIndexOf('(') : -1;
                            _ = Set<Domain.Entity.Curriculum.CurriculumSyllabus>().Add(new()
                            {
                                LegacyId = item.Id,
                                Name = open > 0 ? title[..open].Trim() : title,
                                Code = open > 0 ? title[(open + 1)..^1].Trim() : null,
                                Picture = item.Picture,
                                Slug = slug,
                                ListOrder = item.ListOrder,
                                CreationDate = now,
                            });
                            break;
                        case 11:
                            _ = Set<Domain.Entity.Curriculum.CurriculumTopic>().Add(new()
                            {
                                LegacyId = item.Id,
                                Name = item.Title,
                                IsUnit = item.IsSeason is true || PastPaperOutput.IsSeason(item.Metadata) || title.StartsWith("**", StringComparison.Ordinal),
                                ListOrder = item.ListOrder,
                                CreationDate = now,
                            });
                            break;
                        case 6 when item.IsPaper is true:
                            _ = Set<Domain.Entity.Curriculum.CurriculumPaper>().Add(new() { LegacyId = item.Id, Name = title, ShortLabel = title, ListOrder = item.ListOrder });
                            break;
                        case 6:
                            _ = Set<Domain.Entity.Curriculum.CurriculumResourceType>().Add(new() { LegacyId = item.Id, Name = title, Slug = slug, ListOrder = item.ListOrder });
                            break;
                        case 20:
                            var multiplier = PastPaperPricing.ExtraTypeMultiplier(item.Metadata);
                            _ = Set<Domain.Entity.Curriculum.CurriculumDocumentType>().Add(new()
                            {
                                LegacyId = item.Id,
                                Code = slug,
                                Name = title,
                                ListOrder = item.ListOrder,
                                PriceMultiplier = multiplier == 1 ? null : multiplier,
                            });
                            break;
                        case 22:
                            _ = Set<Domain.Entity.Curriculum.CurriculumExamType>().Add(new() { LegacyId = item.Id, Name = title, ListOrder = item.ListOrder });
                            break;
                        case 29:
                            _ = Set<Domain.Entity.Curriculum.CurriculumVariantOption>().Add(new() { LegacyId = item.Id, Label = title, Code = title, ListOrder = item.ListOrder });
                            break;
                        default:
                            break;
                    }
                }
            }
        }
    }
}
