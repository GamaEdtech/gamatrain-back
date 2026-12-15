namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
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
    /// The native tutorial page, lesson tree and search from our copy, in gama-api's shapes: only published tutorials, the
    /// content's images from our storage and its HTML sanitized, the tree's seasons with their chapters, and a topic search
    /// that also takes the topics linked from another board. The ids and names here are made up.
    /// </summary>
    public sealed class NativeTutorialSourceTests : IDisposable
    {
        private const int Board = 6627;
        private const int Grade = 22;
        private const int Physics = 6529;
        private const int Season1 = 10541;
        private const int Chapter1 = 10543;
        private const int Chapter2 = 10544;
        private const int Season2 = 10550;
        private const int OtherBoardTopic = 20001;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly NativeTutorialSource source;

        public NativeTutorialSourceTests()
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
                new(() => NullLogger<NativeTutorialSource>.Instance),
                new(CdnFake.Create));
            Seed();
        }

        [Fact]
        public async Task ATutorialsPageIsWhatGamaApiShows()
        {
            var result = await source.GetTutorialAsync(1862);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            var data = result.Data!;
            Assert.Equal(("1862", "6627", "22", "0", "6529", "10541+10543"),
                ((string?)data["id"], (string?)data["section"], (string?)data["base"], (string?)data["course"], (string?)data["lesson"], (string?)data["topic"]));
            Assert.Equal(("Board", "Grade 10", "Physics (1)", "1"), ((string?)data["section_title"], (string?)data["base_title"], (string?)data["lesson_title"], (string?)data["status"]));
            Assert.False(data.ContainsKey("course_title"));
            Assert.Equal("https://cdn.test/subjectpicture/phys.jpg", (string?)data["lesson_pic"]);
            Assert.Equal("2026-09-16 08:00:00", (string?)data["up_date"]);
            Assert.Equal("Forces | Newton's laws", (string?)data["pageTitle"]);

            // The season first (its marks taken off), each with its page range.
            Assert.Equal("""[{"id":"10541","order":"1","title":"Mechanics","season":true,"pages":{"from":null,"to":null}},{"id":"10543","order":"2","title":"Forces","season":false,"pages":{"from":null,"to":null}}]""",
                data["topic_info"]!.ToJsonString());

            // gama-api's image links point at our storage; the script is removed.
            var content = (string?)data["content"];
            Assert.Contains("https://cdn.test/tutorial/2026/09/1862_a.png", content, StringComparison.Ordinal);
            Assert.DoesNotContain("core.gamatrain.com", content, StringComparison.Ordinal);
            Assert.DoesNotContain("<script", content, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task RelatedTutorialsAreTheSubjectsThenTheGradesPublishedOnes()
        {
            // Another subject of the same grade fills the row once the subject's own run out; never the tutorial itself or a draft.
            var otherSubject = AddTutorial(1870, $"{Chapter1}", "Chemistry | Atoms", subject: 7003, day: 20);
            otherSubject.PlaceInput = otherSubject.PlaceInput! with { Grade = Grade };
            _ = AddTutorial(1871, $"{Chapter1}", "Another grade", subject: 7004, day: 21);
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var result = await source.GetRelatedTutorialsAsync("tutorial", 1862);

            Assert.Equal(["1864", "1863", "1870"], result.Data!.Select(t => (string?)t!["id"]));
            Assert.Equal(("Waves | Sound", "Waves-Sound", "Ethan"), ((string?)result.Data![0]!["title"], (string?)result.Data[0]!["title_url"], (string?)result.Data[0]!["first_name"]));
        }

        [Fact]
        public async Task ThePageHasItsLatestEmbeddableYouTubeVideo()
        {
            Assert.Null((await source.GetTutorialAsync(1862)).Data!["video"]);

            // A private or unpublished video is never shown; the latest public or unlisted one is.
            foreach (var (youTubeId, status, privacy, day) in new[]
            {
                ("oldPublic01", TutorialVideoStatus.Published, VideoPrivacy.Public, 1),
                ("newUnlist01", TutorialVideoStatus.Published, VideoPrivacy.Unlisted, 2),
                ("private0001", TutorialVideoStatus.Published, VideoPrivacy.Private, 3),
                ("pending0001", TutorialVideoStatus.Approved, VideoPrivacy.Public, 4),
            })
            {
                _ = context.Set<TutorialVideo>().Add(new()
                {
                    TutorialId = 1862,
                    DurationSeconds = 207,
                    Status = status,
                    Privacy = privacy,
                    Title = "Forces explained",
                    Description = "Watch",
                    CategoryId = "27",
                    Language = "en",
                    CreationUserId = 1,
                    CreationDate = DateTimeOffset.UtcNow,
                    YouTubeVideoId = youTubeId,
                    PublishDate = new DateTimeOffset(2026, 12, day, 9, 30, 0, TimeSpan.Zero),
                });
            }

            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var video = (await source.GetTutorialAsync(1862)).Data!["video"]!;
            Assert.Equal(("newUnlist01", "Forces explained", "PT3M27S", "2026-12-02T09:30:00+00:00"),
                ((string?)video["youtubeId"], (string?)video["title"], (string?)video["duration"], (string?)video["uploadDate"]));
            Assert.Equal(("https://www.youtube.com/embed/newUnlist01", "https://i.ytimg.com/vi/newUnlist01/hqdefault.jpg"),
                ((string?)video["embedUrl"], (string?)video["thumbnailUrl"]));
            Assert.Equal(["newUnlist01"], (await source.GetTutorialAsync(1862)).Data!["videos"]!.AsArray().Select(t => (string?)t!["youtubeId"]));
        }

        [Fact]
        public async Task AVideoSeriesShowsItsPublishedPartsInOrderAndReplacesTheSingleVideo()
        {
            // An older single video, then a series whose part 2 went up before part 1's newer upload, and an unpublished part 3.
            foreach (var (youTubeId, part, status, day) in new (string, int?, TutorialVideoStatus, int)[]
            {
                ("single00001", null, TutorialVideoStatus.Published, 1),
                ("part2xxxxxx", 2, TutorialVideoStatus.Published, 2),
                ("part1xxxxxx", 1, TutorialVideoStatus.Published, 3),
                ("part3xxxxxx", 3, TutorialVideoStatus.Approved, 4),
            })
            {
                _ = context.Set<TutorialVideo>().Add(new()
                {
                    TutorialId = 1862,
                    DurationSeconds = 240,
                    Status = status,
                    Privacy = VideoPrivacy.Public,
                    Title = $"Forces explained {part}",
                    CategoryId = "27",
                    Language = "en",
                    CreationUserId = 1,
                    CreationDate = DateTimeOffset.UtcNow,
                    YouTubeVideoId = youTubeId,
                    PublishDate = new DateTimeOffset(2026, 12, day, 9, 30, 0, TimeSpan.Zero),
                    PartNumber = part,
                    PartCount = part is null ? null : 3,
                    PartTitle = part is null ? null : $"Part name {part}",
                    AfterHeading = part is null ? null : $"Heading {part}",
                    SeriesPlaylistId = part is null ? null : "PL-series",
                });
            }

            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var data = (await source.GetTutorialAsync(1862)).Data!;
            var videos = data["videos"]!.AsArray();
            Assert.Equal(["part1xxxxxx", "part2xxxxxx"], videos.Select(t => (string?)t!["youtubeId"]));
            Assert.Equal((1, 3, "Part name 1", "Heading 1", "https://www.youtube.com/playlist?list=PL-series"),
                ((int?)videos[0]!["part"], (int?)videos[0]!["partCount"], (string?)videos[0]!["partTitle"], (string?)videos[0]!["afterHeading"], (string?)videos[0]!["playlistUrl"]));
            Assert.Equal("part1xxxxxx", (string?)data["video"]!["youtubeId"]);
        }

        [Fact]
        public void ThePageDescriptionIsGamaApisMeta()
        {
            Assert.Equal("درسنامه آموزشی Newton's laws Forces شامل First law، Second law در گاما",
                NativeTutorialSource.PageDescription("درسنامه آموزشی Forces | Newton's laws", "<p>- First law</p>|Second law|First law", "Physics (1)", "Grade 10"));
            // A title without a "book | topic" split takes the subject and grade as the book.
            Assert.Equal("درسنامه آموزشی Forces Physics Grade 10 در گاما", NativeTutorialSource.PageDescription("Forces", null, "Physics (1)", "Grade 10"));
        }

        [Fact]
        public async Task OnlyPublishedTutorialsAreServed()
        {
            Assert.Equal(OperationResult.Failed, (await source.GetTutorialAsync(1900)).OperationResult);
            Assert.Equal(OperationResult.Failed, (await source.GetTutorialAsync(1)).OperationResult);

            var list = (await source.SearchTutorialsAsync($"lesson={Physics}")).Data!["list"]!.AsArray();
            Assert.DoesNotContain(list, t => (string?)t!["id"] == "1900");
            // The card's image is the tutorial's subject picture.
            Assert.All(list, t => Assert.Equal("https://cdn.test/subjectpicture/phys.jpg", (string?)t!["cover_pic"]));
        }

        [Fact]
        public async Task TheLessonTreeIsTheSeasonsWithTheirChaptersTutorials()
        {
            var result = await source.GetLessonTreeAsync(Physics);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            var data = result.Data!;
            Assert.Equal(($"{Physics}", "Physics (1)"), ((string?)data["id"], (string?)data["title"]));
            var list = data["list"]!.AsArray();
            Assert.Equal([$"{Season1}", $"{Season2}"], list.Select(t => (string?)t!["id"]));

            var season = list[0]!;
            Assert.Equal(("Mechanics", true, 2), ((string?)season["title"], (bool)season["season"]!, (int)season["tutorialsNum"]!));
            var chapters = season["chapters"]!.AsArray();
            Assert.Equal([$"{Chapter1}", $"{Chapter2}"], chapters.Select(t => (string?)t!["id"]));
            // Newest change first, never a draft.
            Assert.Equal(["1863", "1862"], chapters[0]!["tutorials"]!.AsArray().Select(t => (string?)t!["id"]));
            Assert.Equal("Forces-Newtons-laws", (string?)chapters[0]!["tutorials"]![1]!["title_url"]);
            Assert.Empty(chapters[1]!["tutorials"]!.AsArray());

            // A season without chapters lists its own tutorials.
            var alone = list[1]!.AsObject();
            Assert.False(alone.ContainsKey("chapters"));
            Assert.Equal(["1864"], alone["tutorials"]!.AsArray().Select(t => (string?)t!["id"]));

            Assert.Equal("wrongLessonId", (await source.GetLessonTreeAsync(Chapter1)).Errors!.Single().Reference);
        }

        [Fact]
        public async Task TheSearchFiltersSortsAndPages()
        {
            var result = await source.SearchTutorialsAsync($"?lesson={Physics}&perpage=2&page=1");

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal(3, (int)result.Data!["num"]!);
            var list = result.Data["list"]!.AsArray();
            // Newest change first by default.
            Assert.Equal(["1864", "1863"], list.Select(t => (string?)t!["id"]));
            var item = list[1]!;
            Assert.Equal(("Ethan", "Carter", "56", "Physics (1)"), ((string?)item["first_name"], (string?)item["last_name"], (string?)item["user_id"], (string?)item["lesson_title"]));
            Assert.Null(item["avatar"]);
            Assert.False(item.AsObject().ContainsKey("content"));

            Assert.Equal(["1862", "1863", "1864"], await IdsAsync($"lesson={Physics}&sortby=subdateAsc"));
            Assert.Equal(["1862"], await IdsAsync("title=Newton"));
            Assert.Empty(await IdsAsync($"section={Board}&base=99"));
        }

        [Fact]
        public async Task ATopicSearchAlsoTakesTheTopicsLinkedFromAnotherBoard()
        {
            // A tutorial of another board on topic 20001, linked to chapter 10543.
            _ = new Curriculum.CurriculumFixture(context).Topic(OtherBoardTopic, "Forces (other board)", 7000);
            _ = AddTutorial(1865, $"{OtherBoardTopic}", "Other board forces", subject: 7000, day: 20);
            _ = await context.SaveChangesAsync();
            await CurriculumLinkTestData.LinkAsync(context, Chapter1, OtherBoardTopic, 7000);

            // The board's own first, then the linked board's (newest change first within each).
            Assert.Equal(["1863", "1862", "1865"], await IdsAsync($"topic={Chapter1}"));
            // The subject's list takes the topics imported into it too.
            Assert.Contains("1865", await IdsAsync($"lesson={Physics}"));
            Assert.DoesNotContain("1865", await IdsAsync($"lesson={Physics}&title=Newton"));
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        private async Task<List<string?>> IdsAsync(string query) =>
            [.. (await source.SearchTutorialsAsync(query)).Data!["list"]!.AsArray().Select(t => (string?)t!["id"])];

        private void Seed()
        {
            _ = new Curriculum.CurriculumFixture(context)
                .Board(Board, "Board", 1)
                .Level(Grade, "Grade 10", Board, 1)
                .Syllabus(Physics, "Physics", Grade, code: "1", order: 1, picture: "phys.jpg")
                .Topic(Season1, "Mechanics", Physics, 1, unit: true)
                .Topic(Chapter1, "Forces", Physics, 2)
                .Topic(Chapter2, "Energy", Physics, 3)
                .Topic(Season2, "Waves", Physics, 4, unit: true);
            _ = context.Set<ApplicationUser>().Add(new() { Id = 56, UserName = "owner@example.test", NormalizedUserName = "OWNER@EXAMPLE.TEST", FirstName = "Ethan", LastName = "Carter", ProfileVisibility = ProfileVisibility.Private, Enabled = true });

            var first = AddTutorial(1862, $"{Season1}+{Chapter1}", "Forces | Newton's laws", day: 16);
            first.Content = """<p>Text <img src="https://core.gamatrain.com/uploads/tutorials/2026/09/1862_a.png"></p><script src="https://polyfill.io/v3/polyfill.min.js"></script>""";
            first.CreationDate = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
            _ = AddTutorial(1863, $"{Chapter1}", "Forces | Friction", day: 17).CreationDate = new DateTimeOffset(2026, 9, 2, 0, 0, 0, TimeSpan.Zero);
            _ = AddTutorial(1864, $"{Season2}", "Waves | Sound", day: 18).CreationDate = new DateTimeOffset(2026, 9, 3, 0, 0, 0, TimeSpan.Zero);
            AddTutorial(1900, $"{Chapter1}", "Draft", day: 19).Status = TutorialStatus.Pending;
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        private Tutorial AddTutorial(long id, string topics, string title, int subject = Physics, int day = 16)
        {
            Tutorial tutorial = new()
            {
                Id = id,
                CoreOwnerId = 900001,
                DisplayOwnerUserId = 56,
                PlaceInput = new(subject == Physics ? Board : 7001, subject == Physics ? Grade : 7002, subject),
                TopicsInput = new(topics),
                Title = title,
                Description = "<p>- First law</p>|Second law",
                Content = "<p>Text</p>",
                Status = TutorialStatus.Confirmed,
                ViewCount = 120,
                CreationDate = new DateTimeOffset(2026, 9, 15, 11, 46, 32, TimeSpan.Zero),
                LastModifyDate = new DateTimeOffset(2026, 9, day, 8, 0, 0, TimeSpan.Zero),
                SyncDate = DateTimeOffset.UtcNow,
            };
            _ = context.Set<Tutorial>().Add(tutorial);
            return tutorial;
        }
    }
}
