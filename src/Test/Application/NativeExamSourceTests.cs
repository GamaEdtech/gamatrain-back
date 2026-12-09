namespace GamaEdtech.Test.Application
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.ExamBuilder;
    using GamaEdtech.Data.Dto.ExamImport;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using CdnFake = GamaEdtech.Test.Application.NativePastPaperSourceTests.CdnFake;
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// The native exam reads from our copy, in gama-api's shapes: the exam page (with the caller's own attempt), a question's page
    /// and a random practice question (never locked), the search's exam tab, and what the export reads. Only published exams and
    /// confirmed questions are public; images come from our storage; no Jalali dates. The ids and names here are made up.
    /// </summary>
    public sealed class NativeExamSourceTests : IDisposable
    {
        private const int Board = 6627;
        private const int Grade = 22;
        private const int Biology = 6346;
        private const int Chemistry = 6347;
        private const int Cells = 10931;
        private const int OtherBoardCells = 20001;
        private const int Paper1 = 6042;

        private static readonly string[] SubjectCodes = ["xkTC9v", "pQ2"];

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly NativeExamSource source;

        public NativeExamSourceTests()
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

            source = new(
                new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
                new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<NativeExamSource>.Instance),
                new(CdnFake.Create),
                new(() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Migration:PastPapers:FallbackOwnerUserId"] = "56" }).Build()));
            Seed();
        }

        [Fact]
        public async Task RelatedExamsAreTheSubjectsThenTheGradesConfirmedOnes()
        {
            // The subject's confirmed exams first, then the grade's; never the exam itself or a draft.
            _ = context.Set<Exam>().Add(Exam(2543, "Biology mock", "77448", Biology, null, year: 2026, month: 5));
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var result = await source.GetRelatedExamsAsync("exam", 2540);

            Assert.Equal(["2543", "2542"], result.Data!.Select(t => (string?)t!["id"]));
            Assert.Equal(("Biology mock", "Biology-mock", "40"), ((string?)result.Data![0]!["title"], (string?)result.Data[0]!["title_url"], (string?)result.Data[0]!["tests_num"]));
            Assert.True(result.Data[0]!.AsObject().ContainsKey("thumb_pic"));
        }

        [Fact]
        public async Task AnExamsPageIsWhatGamaApiShows()
        {
            var result = await source.GetExamDetailsAsync(new() { ExamId = 2540, SecretKey = null });

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            var data = result.Data!;
            Assert.Equal(("2540", "UsrkkH", "1718", "Science Combined 0653-11 May Jun 2026 Online Exam", "40", "45"),
                ((string?)data["id"], (string?)data["code"], (string?)data["user_"], (string?)data["title"], (string?)data["tests_num"], (string?)data["azmoon_time"]));
            Assert.Equal("""["77448","77449"]""", data["tests"]!.ToJsonString());
            Assert.Equal(("Cambridge", "IGCSE", "Biology", "Paper 1"), ((string?)data["section_title"], (string?)data["base_title"], (string?)data["lesson_title"], (string?)data["azmoon_type_title"]));
            Assert.Equal(("Science-Combined-0653-11-May-Jun-2026-Online-Exam", "Jun", "45350"), ((string?)data["title_url"], (string?)data["edu_month_title"], (string?)data["paperID"]));
            Assert.Equal("https://cdn.test/thumbnail/UsrkkH_azmoon_1.png", (string?)data["thumb_pic_url"]);
            // Free to take; the PDF a unit per question, rounded to ten.
            Assert.Equal("""{"participation":{"price":0},"pdf":{"price":40}}""", data["price"]!.ToJsonString());
            Assert.True((bool)data["participable"]!);
            Assert.Equal((true, true, true, false, false), ((bool)data["freetime"]!, (bool)data["participateTime"]!, (bool)data["pdf"]!, (bool)data["owner"]!, (bool)data["examUserData"]!));
            Assert.Equal(("Marila", "Lombrozo", "0"), ((string?)data["first_name"], (string?)data["last_name"], (string?)data["username"]));
            // The topics decoded as gama-api sends them on the page.
            Assert.Equal("""[{"id":"10931","order":"1","title":"Cells","season":false,"pages":{"from":null,"to":null}}]""", data["topics"]!.ToJsonString());
            // No Jalali dates: they mean nothing on this site.
            Assert.DoesNotContain(data, t => t.Key.Contains("jalali", StringComparison.Ordinal));
        }

        [Fact]
        public async Task TheCallersOwnAttemptIsOnTheirPage()
        {
            var signedIn = (await source.GetExamDetailsAsync(new() { ExamId = 2540, SecretKey = null, UserId = 57 })).Data!;
            Assert.Equal(("""{"id":"1830","status":"1"}""", "57"), (signedIn["examUserData"]!.ToJsonString(), (string?)signedIn["uid"]));

            // An exam whose gama-api owner has no account here shows the fallback author, as the past papers do.
            var unlinked = context.Set<Exam>().Single(t => t.Id == 2542);
            unlinked.OwnerUserId = null;
            // gama-api sends a missing month as "0".
            unlinked.EduMonth = null;
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var fallback = (await source.GetExamDetailsAsync(new() { ExamId = 2542, SecretKey = null })).Data!;
            Assert.Equal(("Marila", "0"), ((string?)fallback["first_name"], (string?)fallback["edu_month"]));

            // A draft is the owner's only.
            Assert.Equal(OperationResult.Failed, (await source.GetExamDetailsAsync(new() { ExamId = 2541, SecretKey = null })).OperationResult);
            var own = (await source.GetExamDetailsAsync(new() { ExamId = 2541, SecretKey = null, UserId = 56 })).Data!;
            Assert.True((bool)own["owner"]!);
            Assert.False((bool)own["participable"]!);
        }

        [Fact]
        public async Task ATimedExamOpensAndClosesOnItsDates()
        {
            var exam = context.Set<Exam>().Single(t => t.Id == 2540);
            exam.StartDate = DateTimeOffset.UtcNow.AddHours(-1);
            exam.EndDate = DateTimeOffset.UtcNow.AddHours(1);
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var open = (await source.GetExamDetailsAsync(new() { ExamId = 2540, SecretKey = null })).Data!;
            Assert.Equal((false, true, false, true, true), ((bool)open["freetime"]!, (bool)open["started"]!, (bool)open["finished"]!, (bool)open["participateTime"]!, (bool)open["participable"]!));

            // A day after its end, gama-api opens it again with no dates.
            exam.StartDate = DateTimeOffset.UtcNow.AddDays(-3);
            exam.EndDate = DateTimeOffset.UtcNow.AddDays(-2);
            _ = context.Update(exam);
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            var reopened = (await source.GetExamDetailsAsync(new() { ExamId = 2540, SecretKey = null })).Data!;
            Assert.Equal((true, null), ((bool)reopened["freetime"]!, (string?)reopened["start_date"]));
        }

        [Fact]
        public async Task AnExamsSamplesAreItsQuestionsWhateverTheirStatusInTheGivenOrder()
        {
            _ = context.Set<ExamQuestion>().Add(Question(77451, "twoQ", "<p>Status 2</p>", 1, Biology, null, status: 2));
            _ = await context.SaveChangesAsync();

            var samples = (await source.GetExamSampleTestsAsync([77450, 77451, 77999, 77448])).Data!;

            // 77450 waits for review and 77451 is at 2 (gama-api refuses both anonymously), but both are part of an exam anyone can
            // start; 77999 doesn't exist.
            Assert.Equal(["77450", "77451", "77448"], samples.Select(t => t.Id));
            Assert.Equal("<p>Which is right?</p>", samples[2].Question);
            Assert.Equal("4", samples[2].TrueAnswer);
        }

        [Fact]
        public async Task AQuestionsPageIsFoundByItsCodeWithItsTitleAndImages()
        {
            var data = (await source.GetExamTestPageAsync("xkTC9v", full: true)).Data!;

            Assert.Equal(("77448", "fourchoice", "Haemoglobin", "<p>Which is right?</p>", "4"),
                ((string?)data["id"], (string?)data["type"], (string?)data["title"], (string?)data["question"], (string?)data["true_answer"]));
            Assert.Equal(("https://cdn.test/examimage/a.png", string.Empty, true), ((string?)data["a_file"], (string?)data["b_file"], (bool)data["testImgAnswers"]!));
            Assert.Equal(("Cells", "Which is right? | Biology IGCSE"), ((string?)data["topic_title"], (string?)data["pageTitle"]));
            Assert.Equal("""{"locked":false,"limit":false,"usage":false,"remained":0}""", data["paywall"]!.ToJsonString());
            Assert.Equal("1862", (string?)data["tutorial_id"]);

            // A question waiting for review is not public.
            Assert.Equal(OperationResult.Failed, (await source.GetExamTestPageAsync("draftQ", full: false)).OperationResult);
        }

        [Fact]
        public async Task ARandomQuestionIsFromTheTopicElseTheSubject()
        {
            Assert.Equal("xkTC9v", (string?)(await source.GetRandomExamTestAsync($"lesson={Biology}&topic={Cells}")).Data!["code"]);
            // No question of that topic: any of the subject's.
            Assert.Contains((string?)(await source.GetRandomExamTestAsync($"lesson={Biology}&topic=99")).Data!["code"], SubjectCodes);
            Assert.Equal(OperationResult.Failed, (await source.GetRandomExamTestAsync($"lesson={Chemistry}")).OperationResult);
        }

        [Fact]
        public async Task TheSearchListsPublishedExamsNewestFirstWithLinkedTopics()
        {
            var all = (await source.SearchExamsAsync($"section={Board}")).Data!;
            Assert.Equal("2", (string?)all["num"]);
            // By year and month, newest first; the draft is not listed.
            Assert.Equal(["2540", "2542"], all["list"]!.AsArray().Select(t => (string?)t!["id"]));
            var item = all["list"]![0]!;
            Assert.Equal(("UsrkkH", "Biology", "@marila"), ((string?)item["code"], (string?)item["lesson_title"], (string?)item["identity"]));
            // The card's image is the exam's subject picture.
            Assert.Equal("https://cdn.test/subjectpicture/bio.jpg", (string?)item["cover_pic"]);
            Assert.Equal((string?)item["lesson_pic"], (string?)item["cover_pic"]);

            Assert.Equal(["2542"], (await source.SearchExamsAsync("title=Chemistry")).Data!["list"]!.AsArray().Select(t => (string?)t!["id"]));
            Assert.Equal(["2540"], (await source.SearchExamsAsync("test_id=77448")).Data!["list"]!.AsArray().Select(t => (string?)t!["id"]));

            // A topic search also takes the exams of a topic linked from another board.
            await CurriculumLinkTestData.LinkAsync(context, Cells, OtherBoardCells, 7000);
            Assert.Equal(["2540", "2542"], (await source.SearchExamsAsync($"topic={Cells}")).Data!["list"]!.AsArray().Select(t => (string?)t!["id"]));
        }

        [Fact]
        public async Task TheExportReadsTheQuestionsInExamOrder()
        {
            var info = (await source.GetExamInformationAsync(new() { ExamId = 2540, SecretKey = null })).Data!;

            Assert.Equal(("Science Combined 0653-11 May Jun 2026 Online Exam", 40, "Marila Lombrozo", 1718L), (info.Exam!.Title, info.Exam.TestsCount, info.Exam.Author, info.Exam.AuthorCoreId!.Value));
            Assert.Equal(['D', 'B'], info.Tests!.Select(t => t.CorrectOption ?? ' '));
            Assert.Equal(("<p>Which is right?</p>", "https://cdn.test/examimage/a.png"), (info.Tests![0].Question, info.Tests[0].OptionAFile));
            Assert.Equal(2, (await source.GetExamQuestionCountAsync(new() { ExamId = 2540, SecretKey = null })).Data);
            Assert.Equal(OperationResult.Failed, (await source.GetExamQuestionCountAsync(new() { ExamId = 2541, SecretKey = null })).OperationResult);
        }

        [Fact]
        public async Task TheOlderResultSummaryIsNotAvailable()
        {
            Assert.Equal("notAvailable", (await source.GetExamResultAsync(new() { ExamId = 2540, SecretKey = "t" })).Errors!.Single().Reference);
            Assert.Equal("Haemoglobin", ExamQuestionText.SplitTitle("<p>@@Haemoglobin@@</p><p>Q</p>").Title);
            Assert.Equal("""{"participation":{"price":300},"pdf":{"price":600}}""",
                NativeExamSource.Price(new() { Title = "x", Status = 1, QuestionCount = 600 }).ToJsonString());
        }

        [Fact]
        public async Task ATeachersQuestionKeepsAtMostTheSourceTheColumnHolds()
        {
            // The builder cut it at 250 before 2026-12-09, and the column holds 200: a longer source failed to save.
            var id = (await source.SaveExamTestAsync(new()
            {
                SecretKey = "t",
                UserId = 57,
                SubjectId = Biology,
                Type = "fourchoice",
                QuestionHtml = "<p>Which?</p>",
                OptionsHtml = ["A", "B", "C", "D"],
                CorrectOption = 1,
                Resource = new string('s', 230),
            })).Data;

            Assert.Equal(200, context.Set<ExamQuestion>().Single(t => t.Id == id).Resource!.Length);
        }

        [Fact]
        public async Task ATeacherBuildsAndPublishesADraftHere()
        {
            // One draft at a time: 56 already has 2541.
            Assert.Equal(2541, (await source.GetCurrentExamIdAsync(new() { SecretKey = "t", UserId = 56 })).Data);
            Assert.Equal("alreadyInProgress", (await source.SaveExamAsync(Draft(56))).Errors!.Single().Reference);
            Assert.Equal("signInExpired", (await source.GetCurrentExamIdAsync(new() { SecretKey = "t" })).Errors!.Single().Reference);

            var examId = (await source.SaveExamAsync(Draft(57))).Data;
            var questionId = (await source.SaveExamTestAsync(new()
            {
                SecretKey = "t",
                UserId = 57,
                BoardId = Board,
                SubjectId = Biology,
                Type = "fourchoice",
                QuestionHtml = "<p>Which?</p><script>x()</script>",
                OptionsHtml = ["A", "B", "C", "D"],
                CorrectOption = 2,
            })).Data;
            Assert.True(examId > 2542);
            Assert.True(questionId > 77450);

            // Someone else's exam or question can't be changed.
            Assert.Equal("accessDenied", (await source.SetExamTestsAsync(new() { SecretKey = "t", UserId = 56, ExamId = examId, TestIds = [questionId] })).Errors!.Single().Reference);
            Assert.Equal("accessDenied", (await source.DeleteExamTestAsync(new() { SecretKey = "t", UserId = 56, Id = questionId })).Errors!.Single().Reference);

            Assert.Equal(OperationResult.Succeeded, (await source.SetExamTestsAsync(new() { SecretKey = "t", UserId = 57, ExamId = examId, TestIds = [questionId, 77449] })).OperationResult);
            Assert.Equal(OperationResult.Succeeded, (await source.PublishExamAsync(new() { SecretKey = "t", UserId = 57, Id = examId })).OperationResult);

            var questions = (await source.GetExamQuestionsAsync(new() { SecretKey = "t", UserId = 57, Id = examId })).Data!.ToList();
            Assert.Equal([questionId, 77449L], questions.Select(t => t.Id));
            Assert.True(questions[0] is { Owner: true, Pending: true, Correct: 2 });
            Assert.DoesNotContain("script", questions[0].Html, StringComparison.Ordinal);

            context.ChangeTracker.Clear();
            var exam = context.Set<Exam>().Single(t => t.Id == examId);
            Assert.Equal((byte)7, exam.Status);
            Assert.Equal(2, exam.QuestionCount);
            Assert.Equal((byte)2, exam.ScoreType);
            Assert.Null((await source.GetCurrentExamIdAsync(new() { SecretKey = "t", UserId = 57 })).Data);
        }

        [Fact]
        public async Task AnExamsTopicsAreSavedAndReadBackKeptWhenLeftOutAndClearedWhenEmpty()
        {
            var draft = Draft(57);
            draft.TopicIds = [Cells, 99999];
            var examId = (await source.SaveExamAsync(draft)).Data;

            // A topic the curriculum doesn't know is skipped.
            var read = (await source.GetExamAsync(new() { SecretKey = "t", UserId = 57, Id = examId })).Data!;
            Assert.Equal([(Cells, "Cells")], read.Topics!.Select(t => (t.Id, t.Title)));

            var edit = Draft(57);
            edit.ExamId = examId;
            edit.Title = "Renamed";
            Assert.Equal(OperationResult.Succeeded, (await source.SaveExamAsync(edit)).OperationResult);
            Assert.Equal([Cells], (await source.GetExamAsync(new() { SecretKey = "t", UserId = 57, Id = examId })).Data!.Topics!.Select(t => t.Id));

            edit.TopicIds = [];
            Assert.Equal(OperationResult.Succeeded, (await source.SaveExamAsync(edit)).OperationResult);
            Assert.Empty((await source.GetExamAsync(new() { SecretKey = "t", UserId = 57, Id = examId })).Data!.Topics!);
        }

        [Fact]
        public async Task TheCallersExamsFilterByBoardGradeAndSubjectWithTheirParticipants()
        {
            var biology = (await source.SaveExamAsync(Draft(57))).Data;
            var mine = (await source.GetExamsAsync(new() { SecretKey = "t", UserId = 57 })).Data!;
            Assert.Equal([biology], mine.List!.Select(t => t.Id));
            Assert.True(mine.List!.Single() is { ParticipantCount: 0, CreationDate: not null });

            Assert.Equal([biology], (await source.GetExamsAsync(new() { SecretKey = "t", UserId = 57, BoardId = Board, SubjectId = Biology })).Data!.List!.Select(t => t.Id));
            Assert.Empty((await source.GetExamsAsync(new() { SecretKey = "t", UserId = 57, SubjectId = Chemistry })).Data!.List!);

            // A filter the curriculum doesn't know matches nothing.
            Assert.Empty((await source.GetExamsAsync(new() { SecretKey = "t", UserId = 57, SubjectId = 999999 })).Data!.List!);
        }

        [Fact]
        public async Task TheBankHasPublishedQuestionsAndTheCallersOwn()
        {
            var own = (await source.SaveExamTestAsync(new()
            {
                SecretKey = "t",
                UserId = 57,
                BoardId = Board,
                SubjectId = Biology,
                Type = "tf",
                QuestionHtml = "<p>Mine</p>",
                OptionsHtml = ["True", "False"],
                CorrectOption = 1,
            })).Data;

            var bank = (await source.SearchBankAsync(new() { UserId = 57, BoardId = Board, SubjectId = Biology })).Data!;

            // 77450 waits for review and isn't the caller's; theirs waits too but is shown to them.
            Assert.Equal([own, 77449L, 77448L], bank.List!.Select(t => t.Id));
            Assert.Equal(3, bank.TotalRecordsCount);
            Assert.True(bank.List!.First() is { Owner: true, Status: 0, Type: "tf", CorrectOption: 1 });

            // The test maker shows each question with its images, subject and topic names.
            var cells = bank.List!.Single(t => t.Id == 77448);
            Assert.NotNull(cells.OptionImages[0]);
            Assert.Null(cells.OptionImages[1]);
            Assert.Null(cells.QuestionImage);
            Assert.Equal("Biology", cells.Subject);
            Assert.Equal(["Cells"], cells.TopicTitles);
            Assert.Empty(bank.List!.Single(t => t.Id == 77449).TopicTitles);

            // "My own tests": only the caller's.
            Assert.Equal([own], (await source.SearchBankAsync(new() { UserId = 57, SubjectId = Biology, Mine = true })).Data!.List!.Select(t => t.Id));
            Assert.Equal("signInExpired", (await source.SearchBankAsync(new())).Errors!.Single().Reference);
        }

        [Fact]
        public async Task AQuestionReadsBackAsItIsChangedWithItsOptionLayoutWorkedOut()
        {
            // Short options: all in one row (4), as gama-api lays them out.
            var id = (await source.SaveExamTestAsync(new()
            {
                SecretKey = "t",
                UserId = 57,
                BoardId = Board,
                SubjectId = Biology,
                Level = 2,
                Type = "fourchoice",
                QuestionHtml = "<p>Which?</p>",
                OptionsHtml = ["A", "B", "C", "D"],
                CorrectOption = 3,
                Resource = "Paper 1, Q4",
                QuestionFile = "q.png",
            })).Data;
            var read = (await source.GetQuestionAsync(new() { SecretKey = "t", UserId = 57, Id = id })).Data!;
            Assert.Equal((4, "fourchoice", 3, "Paper 1, Q4", "q.png", false), (read.ViewType, read.Type, read.CorrectOption, read.Resource, read.QuestionFile, read.ImageOptions));
            Assert.Equal(["A", "B", "C", "D"], read.OptionsHtml);
            Assert.Equal("accessDenied", (await source.GetQuestionAsync(new() { SecretKey = "t", UserId = 56, Id = id })).Errors!.Single().Reference);

            // Sent back with longer options, the layout follows them and nothing else changes.
            var request = Back(read);
            request.OptionsHtml = ["<p>A long option of about forty characters</p>", "B", "C", "D"];
            Assert.Equal(id, (await source.SaveExamTestAsync(request)).Data);
            var after = (await source.GetQuestionAsync(new() { SecretKey = "t", UserId = 57, Id = id })).Data!;
            Assert.Equal((2, read.QuestionHtml, read.Level, read.Resource, read.QuestionFile), (after.ViewType, after.QuestionHtml, after.Level, after.Resource, after.QuestionFile));

            static SaveExamTestRequestDto Back(ExamBuilderQuestionDto q) => new()
            {
                SecretKey = "t",
                UserId = 57,
                Id = q.Id,
                BoardId = q.BoardId,
                GradeId = q.GradeId,
                CourseId = q.CourseId,
                SubjectId = q.SubjectId,
                TopicId = q.TopicId,
                Level = q.Level,
                Type = q.Type!,
                QuestionHtml = q.QuestionHtml!,
                OptionsHtml = [.. q.OptionsHtml.Select(t => t ?? string.Empty)],
                CorrectOption = q.CorrectOption,
                AnswerHtml = q.AnswerHtml,
                Resource = q.Resource,
                ImageOptions = q.ImageOptions,
            };
        }

        [Theory]
        [InlineData(1, false, "<p>density</p>|<p>mass</p>|<p>shape</p>|<p>volume</p>", 4)]
        [InlineData(1, false, "<p>xxxxxxxxxxxxxxxxxxxxxxxx</p>|B|C|D", 4)]
        [InlineData(1, false, "<p>xxxxxxxxxxxxxxxxxxxxxxxxx</p>|B|C|D", 2)]
        [InlineData(1, false, "<p>with &amp; one entity, xxxxxxxxxxxxxxxxxxxxxxxxxxxxxx</p>|B|C|D", 2)]
        [InlineData(1, false, "<p>with &amp; one entity, xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx</p>|B|C|D", 1)]
        [InlineData(1, true, "|||", 1)]
        [InlineData(4, false, "<p>Short</p>|<p>Short</p>|<p>a very long third option the two-choice ignores entirely</p>|", 4)]
        [InlineData(8, false, "True|False||", 4)]
        [InlineData(2, false, "|||", 1)]
        public void TheOptionLayoutIsGamaApis(byte type, bool imageOptions, [NotNull] string options, byte layout) =>
            Assert.Equal(layout, ExamQuestionLayout.For(type, imageOptions, options.Split('|')));

        private static SaveExamRequestDto Draft(long userId) => new()
        {
            SecretKey = "t",
            UserId = userId,
            BoardId = Board,
            GradeId = Grade,
            SubjectId = Biology,
            PaperId = Paper1,
            DurationMinutes = 45,
            Title = "Biology 5090/11 May/June 2026",
            NegativeMarking = true,
        };

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        private void Seed()
        {
            _ = new Curriculum.CurriculumFixture(context)
                .Board(Board, "Cambridge")
                .Level(Grade, "IGCSE", Board)
                .Syllabus(Biology, "Biology", Grade, picture: "bio.jpg")
                .Syllabus(Chemistry, "Chemistry", Grade)
                .Topic(Cells, "Cells", Biology, 1)
                .Topic(OtherBoardCells, "Cells (other board)", 7000, 1)
                .ExamType(Paper1, "Paper 1");
            context.Set<ApplicationUser>().AddRange(
                new ApplicationUser { Id = 56, UserName = "u56", NormalizedUserName = "U56", FirstName = "Marila", LastName = "Lombrozo", Handle = "marila", ProfileVisibility = ProfileVisibility.Private, Enabled = true },
                new ApplicationUser { Id = 57, UserName = "u57", NormalizedUserName = "U57", ProfileVisibility = ProfileVisibility.Private, Enabled = true });

            context.Set<Exam>().AddRange(
                Exam(2540, "Science Combined 0653-11 May Jun 2026 Online Exam", "77448,77449", Biology, $"{Cells}", year: 2026, month: 6),
                Exam(2541, "Draft exam", "77448", Biology, null, year: 2026, month: 7, status: 6),
                Exam(2542, "Chemistry predicted", "77449", Chemistry, $"{OtherBoardCells}", year: 2025, month: 11));
            context.Set<ExamQuestion>().AddRange(
                Question(77448, "xkTC9v", "<p>@@Haemoglobin@@</p><p>Which is right?</p>", 4, Biology, $"{Cells}", fileA: "a.png"),
                Question(77449, "pQ2", "<p>Second</p>", 2, Biology, null),
                Question(77450, "draftQ", "<p>Waiting</p>", 1, Biology, $"{Cells}", status: 0));
            _ = context.Set<ExamAttempt>().Add(new() { Id = 1830, CoreUserId = 900, UserId = 57, ExamId = 2540, Status = 1, ResultScore = "70", CreationDate = DateTimeOffset.UtcNow, SyncDate = DateTimeOffset.UtcNow });
            _ = context.Set<Tutorial>().Add(new() { Id = 1862, CoreOwnerId = 1, Title = "Cells", TopicsInput = new($"{Cells}"), Status = TutorialStatus.Confirmed, CreationDate = DateTimeOffset.UtcNow, SyncDate = DateTimeOffset.UtcNow });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        private static Exam Exam(long id, string title, string questions, int subject, string? topics, short year, byte month, byte status = 1) => new()
        {
            Id = id,
            CoreOwnerId = 1718,
            OwnerUserId = 56,
            PlaceInput = new(Board, Grade, subject, ExamType: Paper1),
            TopicsInput = new(topics),
            Type = 1,
            Title = title,
            QuestionIds = questions,
            QuestionCount = 40,
            DurationMinutes = 45,
            ScoreType = 1,
            Code = id == 2540 ? "UsrkkH" : $"C{id}",
            EduYear = year,
            EduMonth = month,
            FilePdf = "UsrkkH_x.pdf",
            Thumbnail = id == 2540 ? "uploads/thumbs/UsrkkH_azmoon_1.png" : null,
            Status = status,
            Metadata = """{"paperID":"45350","app":"v5"}""",
            CreationDate = new DateTimeOffset(2026, 11, 16, 0, 47, 53, TimeSpan.Zero),
            LastModifyDate = new DateTimeOffset(2026, 11, 16, 0, 47, 53, TimeSpan.Zero),
            SyncDate = DateTimeOffset.UtcNow,
        };

        private static ExamQuestion Question(long id, string code, string text, byte trueAnswer, int subject, string? topics, byte status = 1, string? fileA = null) => new()
        {
            Id = id,
            CoreOwnerId = 1218,
            Code = code,
            PlaceInput = new(Board, Grade, subject),
            TopicsInput = new(topics),
            Type = 1,
            Question = text,
            AnswerA = "<p>A</p>",
            AnswerB = "<p>B</p>",
            AnswerC = "<p>C</p>",
            AnswerD = "<p>D</p>",
            FileA = fileA,
            TrueAnswer = trueAnswer,
            AnswerViewType = 4,
            Status = status,
            CreationDate = new DateTimeOffset(2022, 11, 8, 12, 1, 49, TimeSpan.Zero),
            LastModifyDate = new DateTimeOffset(2022, 11, 8, 12, 1, 49, TimeSpan.Zero),
            SyncDate = DateTimeOffset.UtcNow,
        };
    }
}
