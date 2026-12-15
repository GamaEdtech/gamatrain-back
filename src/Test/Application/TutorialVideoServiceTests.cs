namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.File;
    using GamaEdtech.Data.Dto.Provider.Video;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using Fake = GamaEdtech.Test.ExamImport.McpSignOutTests.Fake;
    using Part = GamaEdtech.Data.Dto.Tutorial.TutorialVideoPartDto;
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// Tutorial videos: the bot's upload is filled from the tutorial and waits for review, the admin's fields follow YouTube's
    /// rules, only a reviewed video is approved, the job uploads approved videos within the daily limit and only when YouTube
    /// is set up, removes the stored file and drops the cached page, and an edit of a published video goes to YouTube first.
    /// The ids and names here are made up.
    /// </summary>
    public sealed class TutorialVideoServiceTests : IDisposable
    {
        private const long TutorialId = 1500;
        private const long Bot = 77;
        private const long Admin = 5;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly List<string> removedCacheKeys = [];
        private readonly List<string?> removedFiles = [];
        private readonly List<VideoUploadRequestDto> uploads = [];
        private readonly List<(string Id, VideoMetadataDto Metadata)> updates = [];
        private bool youTubeConfigured = true;
        private ResultData<string> uploadAnswer = new(OperationResult.Succeeded) { Data = "abcDEF12345" };
        private ResultData<bool> updateAnswer = new(OperationResult.Succeeded) { Data = true };
        private readonly List<(string Id, string ContentType)> thumbnails = [];
        private ResultData<bool> thumbnailAnswer = new(OperationResult.Succeeded) { Data = true };
        private int maxUploadsPerDay = 5;
        private readonly List<string> playlistCalls = [];
        private ResultData<string> createPlaylistAnswer = new(OperationResult.Succeeded) { Data = "PL-physics" };
        private ResultData<string> sectionAnswer = new(OperationResult.Succeeded) { Data = "SEC-high" };

        public TutorialVideoServiceTests()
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
            _ = context.Set<Tutorial>().Add(new()
            {
                Id = TutorialId,
                Title = "Thermal energy",
                Description = "Particles | Temperature",
                Keywords = "thermal energy | temperature | heat transfer",
                Content = "<p>Heat</p>",
                Status = TutorialStatus.Confirmed,
            });
            _ = context.SaveChanges();
        }

        [Fact]
        public async Task TheBotsUploadIsFilledFromTheTutorialAndWaits()
        {
            var result = await Service().CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 207, Metadata = new() { Tags = ["physics", "heat"] } });

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            var video = await VideoAsync(result.Data);
            Assert.Equal((TutorialVideoStatus.Pending, "Thermal energy", "stored-1", Bot), (video.Status, video.Title, video.FileId, video.CreationUserId));
            Assert.Contains("https://gamatrain.com/tutorial/1500/Thermal-energy", video.Description, StringComparison.Ordinal);
            Assert.Equal("physics\nheat", video.Tags);
            Assert.Equal((TutorialVideoService.EducationCategory, "en", VideoPrivacy.Public), (video.CategoryId, video.Language, video.Privacy));
        }

        [Fact]
        public async Task AnUploadThatIsNotAnMp4OrHasNoTutorialIsRefused()
        {
            var service = Service();

            Assert.Equal(OperationResult.NotValid, (await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4("clip.mov"), DurationSeconds = 10 })).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.CreateAsync(Bot, new() { TutorialId = 9, File = Mp4(), DurationSeconds = 10 })).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 0 })).OperationResult);
            Assert.Empty(await context.Set<TutorialVideo>().ToListAsync());
        }

        [Fact]
        public void TheFieldsFollowYouTubesRules()
        {
            TutorialVideo video = new() { Title = "Old" };

            var errors = TutorialVideoService.Apply(video, new() { Title = new string('a', 101), Description = "a <b>", Tags = ["one, two"], CategoryId = "x", Language = "English" });

            Assert.Equal(["title", "description", "tags", "categoryId", "language"], errors!.Select(t => t.Reference));
            Assert.Null(TutorialVideoService.Apply(video, new() { Title = "  Heat   and  temperature ", Tags = ["heat", "Heat", " ", "thermal energy"], Privacy = VideoPrivacy.Unlisted }));
            Assert.Equal(("Heat and temperature", "heat\nthermal energy", VideoPrivacy.Unlisted), (video.Title, video.Tags, video.Privacy));
        }

        [Theory]
        [InlineData(207, "PT3M27S")]
        [InlineData(45, "PT45S")]
        [InlineData(3725, "PT1H2M5S")]
        public void TheDurationIsIso8601(int seconds, string expected) => Assert.Equal(expected, TutorialVideoService.IsoDuration(seconds));

        [Fact]
        public async Task ApprovingSavesTheReviewedFieldsAndOnlyAReviewedVideoIsApproved()
        {
            var id = await AddAsync(TutorialVideoStatus.Pending);
            var service = Service();

            var result = await service.ApproveAsync(id, Admin, new() { Title = "Thermal energy explained", Tags = ["heat"] });

            Assert.True(result.Data);
            var video = await VideoAsync(id);
            Assert.Equal((TutorialVideoStatus.Approved, "Thermal energy explained", "heat", Admin), (video.Status, video.Title, video.Tags, video.ReviewUserId!.Value));
            Assert.Equal(OperationResult.NotValid, (await service.ApproveAsync(id, Admin, new())).OperationResult);
        }

        [Fact]
        public async Task TheJobUploadsApprovedVideosRemovesTheFileAndDropsTheCachedPage()
        {
            var id = await AddAsync(TutorialVideoStatus.Approved);
            var pending = await AddAsync(TutorialVideoStatus.Pending);

            await Service().PublishApprovedAsync();

            var video = await VideoAsync(id);
            Assert.Equal((TutorialVideoStatus.Published, "abcDEF12345", null), (video.Status, video.YouTubeVideoId, video.FileId));
            _ = Assert.NotNull(video.PublishDate);
            Assert.Equal("Thermal energy", Assert.Single(uploads).Metadata.Title);
            Assert.Equal(["file-1"], removedFiles);
            Assert.Contains(SearchService.TutorialCacheKey(TutorialId), removedCacheKeys);
            Assert.Equal(TutorialVideoStatus.Pending, (await VideoAsync(pending)).Status);
        }

        [Fact]
        public async Task APartIsStoredAndASecondCopyOrAnotherPartCountIsRefused()
        {
            var service = Service();
            Part part = new() { Number = 1, Count = 3, Title = "  Why   freshwater is scarce ", AfterHeading = "Population and Water Resources" };

            var first = await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 240, Part = part });

            Assert.Equal(OperationResult.Succeeded, first.OperationResult);
            var video = await VideoAsync(first.Data);
            Assert.Equal((1, 3, "Why freshwater is scarce", "Population and Water Resources"), (video.PartNumber, video.PartCount, video.PartTitle, video.AfterHeading));
            Assert.Equal((1, 3), ((await service.GetAsync(first.Data)).Data!.Part!.Number, (await service.GetAsync(first.Data)).Data!.Part!.Count));

            Assert.Equal(OperationResult.NotValid, (await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 240, Part = part })).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 240, Part = new() { Number = 2, Count = 4, Title = "Use" } })).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 240, Part = new() { Number = 4, Count = 3, Title = "Use" } })).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 240, Part = new() { Number = 2, Count = 3, Title = " " } })).OperationResult);

            // Once rejected, the part can be made again.
            Assert.True((await service.RejectAsync(first.Data, Admin, "redo")).Data);
            Assert.Equal(OperationResult.Succeeded, (await service.CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), DurationSeconds = 240, Part = part })).OperationResult);
        }

        [Fact]
        public async Task ASeriesGoesUpInOrderInItsOwnPlaylistLinkedFromEveryPart()
        {
            var second = await AddAsync(TutorialVideoStatus.Approved, part: 2);
            var first = await AddAsync(TutorialVideoStatus.Approved, part: 1);
            createPlaylistAnswer = new(OperationResult.Succeeded) { Data = "PL-series" };

            // Part 2 was reviewed first but waits for part 1.
            await Service().PublishApprovedAsync();

            Assert.Equal((TutorialVideoStatus.Published, TutorialVideoStatus.Approved), ((await VideoAsync(first)).Status, (await VideoAsync(second)).Status));
            Assert.Equal("create Thermal energy (2 parts) Public", playlistCalls[0]);
            Assert.EndsWith("Watch all parts: https://www.youtube.com/playlist?list=PL-series", Assert.Single(uploads).Metadata.Description, StringComparison.Ordinal);
            Assert.Contains("add PL-series abcDEF12345", playlistCalls);
            Assert.Equal(("PL-series", "item-abcDEF12345"), ((await VideoAsync(first)).SeriesPlaylistId, (await VideoAsync(first)).SeriesPlaylistItemId));

            await Service().PublishApprovedAsync();

            Assert.Equal(TutorialVideoStatus.Published, (await VideoAsync(second)).Status);
            Assert.Equal(2, uploads.Count);
            Assert.Contains("list=PL-series", uploads[1].Metadata.Description, StringComparison.Ordinal);
            _ = Assert.Single(playlistCalls, t => t.StartsWith("create Thermal energy", StringComparison.Ordinal));
        }

        [Fact]
        public void ThePlaylistLinkIsAddedOnceAndKeepsTheDescriptionWithinYouTubesLimit()
        {
            const string url = "https://www.youtube.com/playlist?list=PL1";
            Assert.Equal($"Heat\n\nWatch all parts: {url}", TutorialVideoService.WithPlaylistLink("Heat", url));
            Assert.Equal($"Heat\n\nWatch all parts: {url}", TutorialVideoService.WithPlaylistLink($"Heat\n\nWatch all parts: {url}", url));
            var cut = TutorialVideoService.WithPlaylistLink(new string('a', 6000), url)!;
            Assert.True(cut.Length <= TutorialVideoService.DescriptionLength);
            Assert.EndsWith(url, cut, StringComparison.Ordinal);
            Assert.Equal("Thermal energy (4 parts)", TutorialVideoService.SeriesPlaylistOf("Thermal energy", 4, "https://gamatrain.com/tutorial/1").Title);
        }

        [Fact]
        public async Task AFailedUploadIsKeptForARetry()
        {
            var id = await AddAsync(TutorialVideoStatus.Approved);
            uploadAnswer = new(OperationResult.Failed) { Errors = [new() { Message = "quotaExceeded" }] };

            await Service().PublishApprovedAsync();

            var video = await VideoAsync(id);
            Assert.Equal((TutorialVideoStatus.Failed, "quotaExceeded", "file-1"), (video.Status, video.PublishError, video.FileId));
            Assert.Empty(removedFiles);
            Assert.True((await Service().RetryAsync(id)).Data);
            Assert.Equal(TutorialVideoStatus.Approved, (await VideoAsync(id)).Status);
        }

        [Fact]
        public async Task NothingIsUploadedUntilYouTubeIsSetUpOrPastTheDailyLimit()
        {
            var first = await AddAsync(TutorialVideoStatus.Approved);
            youTubeConfigured = false;

            await Service().PublishApprovedAsync();

            Assert.Equal(TutorialVideoStatus.Approved, (await VideoAsync(first)).Status);

            youTubeConfigured = true;
            maxUploadsPerDay = 1;
            var second = await AddAsync(TutorialVideoStatus.Approved);
            await Service().PublishApprovedAsync();
            await Service().PublishApprovedAsync();

            _ = Assert.Single(uploads);
            Assert.Equal(TutorialVideoStatus.Approved, (await VideoAsync(second)).Status);
        }

        [Fact]
        public async Task AnEditOfAPublishedVideoGoesToYouTubeFirst()
        {
            var id = await AddAsync(TutorialVideoStatus.Published, youTubeId: "abcDEF12345");
            var service = Service();

            Assert.True((await service.UpdateAsync(id, new() { Description = "New description" })).Data);
            Assert.Equal(("abcDEF12345", "New description"), (Assert.Single(updates).Id, updates[0].Metadata.Description));

            updateAnswer = new(OperationResult.Failed) { Errors = [new() { Message = "forbidden" }] };
            Assert.Equal(OperationResult.Failed, (await service.UpdateAsync(id, new() { Description = "Refused" })).OperationResult);
            Assert.Equal("New description", (await VideoAsync(id)).Description);
        }

        [Fact]
        public async Task AVideoOnYouTubeCantBeDeletedHere()
        {
            var published = await AddAsync(TutorialVideoStatus.Published, youTubeId: "abcDEF12345");
            var rejected = await AddAsync(TutorialVideoStatus.Rejected);

            Assert.Equal(OperationResult.NotValid, (await Service().DeleteAsync(published)).OperationResult);
            Assert.True((await Service().DeleteAsync(rejected)).Data);
            Assert.Equal(["file-1"], removedFiles);
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task ACoverMustReallyBeASmallJpegOrPng()
        {
            Assert.Null(await TutorialVideoService.CheckThumbnailAsync(Jpeg()));
            Assert.Null(await TutorialVideoService.CheckThumbnailAsync(Image([0x89, 0x50, 0x4E, 0x47, 0x0D], "cover.png")));
            Assert.NotNull(await TutorialVideoService.CheckThumbnailAsync(Image([0x3C, 0x73, 0x76, 0x67], "cover.jpg")));
            Assert.NotNull(await TutorialVideoService.CheckThumbnailAsync(Image([0xFF, 0xD8, 0xFF, 0xE0], "cover.gif")));
            Assert.NotNull(await TutorialVideoService.CheckThumbnailAsync(new FormFile(new MemoryStream(new byte[16]), 0, TutorialVideoService.MaxThumbnailBytes + 1L, "file", "cover.jpg")));
            Assert.Equal(OperationResult.NotValid, (await Service().CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), Thumbnail = Image([1, 2, 3, 4], "cover.jpg"), DurationSeconds = 207 })).OperationResult);
        }

        [Fact]
        public async Task TheCoverIsStoredWithTheVideoAndSetOnYouTubeWhenItIsPublished()
        {
            var created = await Service().CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), Thumbnail = Jpeg(), DurationSeconds = 207 });
            var video = await VideoAsync(created.Data);
            Assert.Equal("stored-1", video.ThumbnailFileId);
            video.Status = TutorialVideoStatus.Approved;
            _ = context.Set<TutorialVideo>().Update(video);
            _ = await context.SaveChangesAsync();

            await Service().PublishApprovedAsync();

            video = await VideoAsync(created.Data);
            Assert.Equal((TutorialVideoStatus.Published, "stored-1", null), (video.Status, video.ThumbnailFileId, video.ThumbnailError));
            Assert.Equal(("abcDEF12345", "image/jpeg"), Assert.Single(thumbnails));
        }

        [Fact]
        public async Task ACoverYouTubeRefusesLeavesTheVideoPublished()
        {
            var created = await Service().CreateAsync(Bot, new() { TutorialId = TutorialId, File = Mp4(), Thumbnail = Jpeg(), DurationSeconds = 207 });
            var video = await VideoAsync(created.Data);
            video.Status = TutorialVideoStatus.Approved;
            _ = context.Set<TutorialVideo>().Update(video);
            _ = await context.SaveChangesAsync();
            thumbnailAnswer = new(OperationResult.Failed) { Errors = [new() { Message = "The channel is not verified." }] };

            await Service().PublishApprovedAsync();

            video = await VideoAsync(created.Data);
            Assert.Equal((TutorialVideoStatus.Published, "The channel is not verified."), (video.Status, video.ThumbnailError));
        }

        [Fact]
        public async Task ReplacingThePublishedCoverGoesToYouTubeFirst()
        {
            var id = await AddAsync(TutorialVideoStatus.Published, "abcDEF12345");
            thumbnailAnswer = new(OperationResult.Failed) { Errors = [new() { Message = "uploadRateLimitExceeded" }] };

            Assert.Equal(OperationResult.Failed, (await Service().SetThumbnailAsync(id, Jpeg())).OperationResult);
            Assert.Null((await VideoAsync(id)).ThumbnailFileId);

            thumbnailAnswer = new(OperationResult.Succeeded) { Data = true };
            Assert.Equal(OperationResult.Succeeded, (await Service().SetThumbnailAsync(id, Jpeg())).OperationResult);
            Assert.Equal("stored-1", (await VideoAsync(id)).ThumbnailFileId);
            Assert.Equal(2, thumbnails.Count);
        }

        [Fact]
        public async Task PublishedVideosGoIntoTheirSubjectsPlaylistWhichGoesPublicInItsLevelsSectionAtThree()
        {
            await PlaceTutorialAsync();
            var first = await AddAsync(TutorialVideoStatus.Published, "vid1");
            _ = await AddAsync(TutorialVideoStatus.Published, "vid2");

            await Service().PublishApprovedAsync();

            Assert.Equal(["create High School · Physics Private", "add PL-physics vid1", "add PL-physics vid2"], playlistCalls);
            var playlist = await context.Set<TutorialVideoPlaylist>().SingleAsync();
            Assert.Equal((2, false), (playlist.VideoCount, playlist.IsPublic));
            Assert.Equal("item-vid1", (await VideoAsync(first)).YouTubePlaylistItemId);
            Assert.Empty(context.Set<TutorialVideoChannelSection>());

            playlistCalls.Clear();
            _ = await AddAsync(TutorialVideoStatus.Published, "vid3");
            await Service().PublishApprovedAsync();

            Assert.Equal(["add PL-physics vid3", "update PL-physics High School · Physics Public", "section  High School PL-physics"], playlistCalls);
            context.ChangeTracker.Clear();
            playlist = await context.Set<TutorialVideoPlaylist>().SingleAsync();
            Assert.Equal((3, true), (playlist.VideoCount, playlist.IsPublic));
            Assert.Equal(("SEC-high", null), ((await context.Set<TutorialVideoChannelSection>().SingleAsync()).YouTubeSectionId, (await context.Set<TutorialVideoChannelSection>().SingleAsync()).Error));

            playlistCalls.Clear();
            await Service().PublishApprovedAsync();
            Assert.Empty(playlistCalls);
        }

        [Fact]
        public async Task APlaylistYouTubeRefusesIsTriedAgainADayLaterAndNeverUndoesThePublish()
        {
            await PlaceTutorialAsync();
            var id = await AddAsync(TutorialVideoStatus.Published, "vid1");
            createPlaylistAnswer = new(OperationResult.Failed) { Errors = [new() { Message = "quota exceeded" }] };

            await Service().PublishApprovedAsync();
            await Service().PublishApprovedAsync();

            var video = await VideoAsync(id);
            Assert.Equal(TutorialVideoStatus.Published, video.Status);
            Assert.Contains("quota exceeded", video.PlaylistError, StringComparison.Ordinal);
            _ = Assert.Single(playlistCalls);
            Assert.Empty(context.Set<TutorialVideoPlaylist>());

            video.PlaylistAttemptDate = DateTimeOffset.UtcNow.AddDays(-2);
            _ = context.Set<TutorialVideo>().Update(video);
            _ = await context.SaveChangesAsync();
            createPlaylistAnswer = new(OperationResult.Succeeded) { Data = "PL-physics" };
            await Service().PublishApprovedAsync();

            video = await VideoAsync(id);
            Assert.Equal(("item-vid1", null), (video.YouTubePlaylistItemId, video.PlaylistError));
        }

        [Fact]
        public async Task OnlyPublicVideosOfAPlacedTutorialGoIntoAPlaylist()
        {
            var unplaced = await AddAsync(TutorialVideoStatus.Published, "vid1");

            await Service().PublishApprovedAsync();

            Assert.Empty(playlistCalls);
            Assert.Equal("The tutorial has no level and subject in the curriculum.", (await VideoAsync(unplaced)).PlaylistError);

            await PlaceTutorialAsync();
            var hidden = await AddAsync(TutorialVideoStatus.Published, "vid2");
            var video = await VideoAsync(hidden);
            video.Privacy = VideoPrivacy.Unlisted;
            _ = context.Set<TutorialVideo>().Update(video);
            _ = await context.SaveChangesAsync();

            await Service().PublishApprovedAsync();

            Assert.Empty(playlistCalls);
            Assert.Null((await VideoAsync(hidden)).YouTubePlaylistItemId);
        }

        private async Task PlaceTutorialAsync()
        {
            _ = context.Set<Domain.Entity.Curriculum.CurriculumQualification>().Add(new() { Id = 21, BoardId = 5, Slug = "high-school", Name = "High School", CreationDate = DateTimeOffset.UtcNow });
            _ = context.Set<Domain.Entity.Curriculum.CurriculumSyllabus>().Add(new() { Id = 30, QualificationId = 21, Slug = "physics", Name = "Physics", CreationDate = DateTimeOffset.UtcNow });
            var tutorial = await context.Set<Tutorial>().SingleAsync(t => t.Id == TutorialId);
            tutorial.CurriculumQualificationId = 21;
            tutorial.CurriculumSyllabusId = 30;
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
        }

        private static FormFile Jpeg() => Image([0xFF, 0xD8, 0xFF, 0xE0, 0x00], "cover.jpg");

        private static FormFile Image(byte[] bytes, string name) => new(new MemoryStream(bytes), 0, bytes.Length, "file", name);

        private static FormFile Mp4(string name = "thermal_energy.mp4") => new(new MemoryStream([0, 0, 0, 24]), 0, 4, "file", name);

        private async Task<long> AddAsync(TutorialVideoStatus status, string? youTubeId = null, int? part = null, int partCount = 2)
        {
            TutorialVideo video = new()
            {
                TutorialId = TutorialId,
                PartNumber = part,
                PartCount = part is null ? null : partCount,
                PartTitle = part is null ? null : $"Part {part}",
                FileId = status == TutorialVideoStatus.Published ? null : "file-1",
                DurationSeconds = 207,
                Status = status,
                Title = "Thermal energy",
                Description = "Heat",
                Tags = "heat",
                CategoryId = TutorialVideoService.EducationCategory,
                Language = "en",
                CreationUserId = Bot,
                CreationDate = DateTimeOffset.UtcNow,
                ReviewDate = status == TutorialVideoStatus.Pending ? null : DateTimeOffset.UtcNow,
                YouTubeVideoId = youTubeId,
                PublishDate = youTubeId is null ? null : DateTimeOffset.UtcNow,
            };
            _ = context.Set<TutorialVideo>().Add(video);
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            return video.Id;
        }

        private async Task<TutorialVideo> VideoAsync(long id)
        {
            context.ChangeTracker.Clear();
            return await context.Set<TutorialVideo>().SingleAsync(t => t.Id == id);
        }

        private TutorialVideoService Service()
        {
            var provider = Fake.Create<IVideoHostProvider>(new()
            {
                ["get_IsConfigured"] = _ => youTubeConfigured,
                ["UploadAsync"] = args =>
                {
                    uploads.Add((VideoUploadRequestDto)args[0]!);
                    return Task.FromResult(uploadAnswer);
                },
                ["UpdateAsync"] = args =>
                {
                    updates.Add(((string)args[0]!, (VideoMetadataDto)args[1]!));
                    return Task.FromResult(updateAnswer);
                },
                ["SetThumbnailAsync"] = args =>
                {
                    thumbnails.Add(((string)args[0]!, (string)args[2]!));
                    return Task.FromResult(thumbnailAnswer);
                },
                ["CreatePlaylistAsync"] = args =>
                {
                    var playlist = (VideoPlaylistDto)args[0]!;
                    playlistCalls.Add($"create {playlist.Title} {playlist.Privacy.Name}");
                    return Task.FromResult(createPlaylistAnswer);
                },
                ["UpdatePlaylistAsync"] = args =>
                {
                    var playlist = (VideoPlaylistDto)args[1]!;
                    playlistCalls.Add($"update {args[0]} {playlist.Title} {playlist.Privacy.Name}");
                    return Task.FromResult(new ResultData<bool>(OperationResult.Succeeded) { Data = true });
                },
                ["AddToPlaylistAsync"] = args =>
                {
                    playlistCalls.Add($"add {args[0]} {args[1]}");
                    return Task.FromResult(new ResultData<string>(OperationResult.Succeeded) { Data = $"item-{args[1]}" });
                },
                ["SaveChannelSectionAsync"] = args =>
                {
                    playlistCalls.Add($"section {args[0]} {args[1]} {string.Join(",", (IReadOnlyList<string>)args[2]!)}");
                    return Task.FromResult(sectionAnswer);
                },
            });
            return new(
                new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
                new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<TutorialVideoService>.Instance),
                new(() => Fake.Create<IFileService>(new()
                {
                    ["CreateFileAsync"] = _ => Task.FromResult(new ResultData<string?>(OperationResult.Succeeded) { Data = "stored-1" }),
                    ["GetFileUrlAsync"] = args => Task.FromResult<Uri?>(new($"https://private.test/{((FileUriRequestDto)args[0]!).FileId}")),
                    ["RemoveFileAsync"] = args =>
                    {
                        removedFiles.Add(((RemoveFileRequestDto)args[0]!).FileId);
                        return Task.FromResult(new ResultData<bool>(OperationResult.Succeeded) { Data = true });
                    },
                })),
                new(() => Fake.Create<ICacheProvider>(new()
                {
                    ["RemoveAsync"] = args =>
                    {
                        removedCacheKeys.Add((string)args[0]!);
                        return Task.CompletedTask;
                    },
                })),
                new(() => Fake.Create<IGenericFactory<IVideoHostProvider, VideoHostType>>(new() { ["GetProvider"] = _ => provider })),
                new(() => Fake.Create<IWebDownloadProvider>(new()
                {
                    ["DownloadAsync"] = _ => Task.FromResult(new ResultData<byte[]>(OperationResult.Succeeded) { Data = [0, 0, 0, 24] }),
                })),
                new(() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["VideoHost:YouTube:MaxUploadsPerDay"] = maxUploadsPerDay.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }).Build()));
        }
    }
}
