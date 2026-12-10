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
    using GamaEdtech.Domain.Entity.Curriculum;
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
            _ = context.Set<ExamAttempt>().Add(new() { Id = ExamId, UserId = UserId, ExamId = 1, Status = 1, CreationDate = DateTimeOffset.UtcNow, SyncDate = DateTimeOffset.UtcNow, PointsDate = DateTimeOffset.UtcNow, TimeSpentSeconds = 3090 });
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

            public Task<long?> CompletePurchaseAsync([NotNull] ContentPurchaseRequestDto requestDto, [NotNull] ContentChargeResponseDto charge)
            {
                CompleteCalls++;
                return CompleteException is null ? Task.FromResult<long?>(1L) : Task.FromException<long?>(CompleteException);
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

            /// <summary>Thrown by the next async save only, as a database would for a lost race.</summary>
            public Exception? FailNextSaveWith { get; set; }

            public override int SaveChanges()
            {
                if (FailOnSave)
                {
                    throw new InvalidOperationException("Save failed");
                }

                var again = Inputs();
                var saved = base.SaveChanges();
                return again is null || !Reapply(again) ? saved : saved + base.SaveChanges();
            }

            public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                if (FailNextSaveWith is { } next)
                {
                    FailNextSaveWith = null;
                    throw next;
                }

                if (FailOnSave)
                {
                    throw new InvalidOperationException("Save failed");
                }

                var again = Inputs();
                var saved = await base.SaveChangesAsync(cancellationToken);
                return again is null || !Reapply(again) ? saved : saved + await base.SaveChangesAsync(cancellationToken);
            }

            /// <summary>
            /// A fixture often adds curriculum rows and the content placed on them in one save; the save looks the old ids up in
            /// the database, where those rows aren't yet, so the content got no keys. The content's inputs are kept here and
            /// given again in a second save. Null when the save adds no curriculum row.
            /// </summary>
            private List<(object Entity, CurriculumPlaceInput? Place, CurriculumTopicsInput? Topics, CurriculumFileTypeInput? Type)>? Inputs()
            {
                var entries = ChangeTracker.Entries().ToList();
                return !entries.Any(t => t.State == Microsoft.EntityFrameworkCore.EntityState.Added && t.Entity.GetType().Namespace == typeof(CurriculumBoard).Namespace)
                    ? null
                    : [.. entries.Select(t => t.Entity switch
                    {
                        PastPaper paper => (t.Entity, Place: paper.PlaceInput, Topics: paper.TopicsInput, Type: (CurriculumFileTypeInput?)null),
                        Tutorial tutorial => (t.Entity, Place: tutorial.PlaceInput, Topics: tutorial.TopicsInput, Type: null),
                        Exam exam => (t.Entity, Place: exam.PlaceInput, Topics: exam.TopicsInput, Type: null),
                        ExamQuestion question => (t.Entity, Place: question.PlaceInput, Topics: question.TopicsInput, Type: null),
                        PastPaperFile file => (t.Entity, Place: null, Topics: null, Type: file.TypeInput),
                        _ => (t.Entity, Place: null, Topics: null, Type: null),
                    }).Where(t => t.Place is not null || t.Topics is not null || t.Type is not null)];
            }

            private static bool Reapply(List<(object Entity, CurriculumPlaceInput? Place, CurriculumTopicsInput? Topics, CurriculumFileTypeInput? Type)> inputs)
            {
                foreach (var (entity, place, topics, type) in inputs)
                {
                    switch (entity)
                    {
                        case PastPaper paper:
                            (paper.PlaceInput, paper.TopicsInput) = (place, topics);
                            break;
                        case Tutorial tutorial:
                            (tutorial.PlaceInput, tutorial.TopicsInput) = (place, topics);
                            break;
                        case Exam exam:
                            (exam.PlaceInput, exam.TopicsInput) = (place, topics);
                            break;
                        case ExamQuestion question:
                            (question.PlaceInput, question.TopicsInput) = (place, topics);
                            break;
                        case PastPaperFile file:
                            file.TypeInput = type;
                            break;
                        default:
                            break;
                    }
                }

                return inputs.Count > 0;
            }
        }
    }
}
