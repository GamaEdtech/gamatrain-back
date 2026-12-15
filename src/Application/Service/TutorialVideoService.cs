namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Text.RegularExpressions;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Provider.Video;
    using GamaEdtech.Data.Dto.Tutorial;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    public sealed partial class TutorialVideoService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<TutorialVideoService>> logger, Lazy<IFileService> fileService, Lazy<ICacheProvider> cacheProvider,
        Lazy<IGenericFactory<IVideoHostProvider, VideoHostType>> videoHostFactory, Lazy<IWebDownloadProvider> webDownloadProvider,
        Lazy<IConfiguration> configuration)
        : ServiceBase<TutorialVideoService>(unitOfWorkProvider, httpContextAccessor, logger), ITutorialVideoService
    {
        /// <summary>The largest video file accepted (and downloaded again for YouTube).</summary>
        public const int MaxFileBytes = 300 * 1024 * 1024;

        /// <summary>The largest cover accepted: YouTube's own limit for a thumbnail.</summary>
        public const int MaxThumbnailBytes = 2 * 1024 * 1024;

        internal const int TitleLength = 100;
        internal const int DescriptionLength = 5000;
        internal const int TagsLength = 500;
        internal const string EducationCategory = "27";
        internal const int MaxParts = 10;
        internal const int PartTitleLength = 100;
        internal const int AfterHeadingLength = 300;
        private const int MaxPageSize = 100;
        private const int MaxDurationSeconds = 12 * 60 * 60;
        private const int DefaultUploadsPerDay = 5;

        /// <summary>A subject's playlist stays private until it holds this many videos, then goes public in its level's section.</summary>
        internal const int PlaylistPublicAt = 3;

        // Playlist work per run of the job (every 10 minutes); each YouTube call costs 50 quota units.
        private const int PlaylistWorkPerRun = 3;
        private const int PlaylistTitleLength = 150;

        // A playlist or section change YouTube refused is tried again this much later, not on every run.
        private static readonly TimeSpan PlaylistRetry = TimeSpan.FromDays(1);

        // An upload that stayed Uploading this long died with the process; the admin may queue it again.
        private static readonly TimeSpan StuckUpload = TimeSpan.FromHours(2);

        public async Task<ResultData<TutorialVideoListDto>> GetListAsync([NotNull] TutorialVideoListRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var query = uow.GetRepository<TutorialVideo>().GetManyQueryable(t => true);
                if (requestDto.Status is { } status)
                {
                    query = query.Where(t => t.Status == status);
                }

                if (requestDto.TutorialId is long tutorialId)
                {
                    query = query.Where(t => t.TutorialId == tutorialId);
                }

                if (requestDto.Privacy is { } privacy)
                {
                    query = query.Where(t => t.Privacy == privacy);
                }

                var pageSize = Math.Clamp(requestDto.PageSize, 1, MaxPageSize);
                var page = Math.Max(requestDto.Page, 1);
                var total = await query.CountAsync();
                var rows = await query.OrderByDescending(t => t.Id).Skip((page - 1) * pageSize).Take(pageSize)
                    .Select(t => new { Video = t, t.Tutorial!.Title, t.Tutorial.Status }).ToListAsync();
                return new(OperationResult.Succeeded)
                {
                    Data = new() { Total = total, Items = [.. rows.Select(t => ToDto(t.Video, t.Title, t.Status))] },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<TutorialVideoDto>> GetAsync(long id)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var row = await uow.GetRepository<TutorialVideo>().GetManyQueryable(t => t.Id == id)
                    .Select(t => new { Video = t, t.Tutorial!.Title, t.Tutorial.Status }).FirstOrDefaultAsync();
                if (row is null)
                {
                    return NotFound<TutorialVideoDto>();
                }

                var data = ToDto(row.Video, row.Title, row.Status);
                if (!string.IsNullOrEmpty(row.Video.FileId))
                {
                    data.PreviewUrl = await fileService.Value.GetFileUrlAsync(new() { FileId = row.Video.FileId, ContainerType = ContainerType.TutorialVideo });
                }

                if (!string.IsNullOrEmpty(row.Video.ThumbnailFileId))
                {
                    data.ThumbnailUrl = await fileService.Value.GetFileUrlAsync(new() { FileId = row.Video.ThumbnailFileId, ContainerType = ContainerType.TutorialVideo });
                }

                return new(OperationResult.Succeeded) { Data = data };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<long>> CreateAsync(long userId, [NotNull] TutorialVideoCreateDto requestDto)
        {
            try
            {
                var file = requestDto.File;
                if (file is null || file.Length == 0 || !string.Equals(Path.GetExtension(file.FileName), ".mp4", StringComparison.OrdinalIgnoreCase))
                {
                    return NotValid<long>("An MP4 video file is required.", "file");
                }

                if (file.Length > MaxFileBytes)
                {
                    return NotValid<long>($"The video is larger than {MaxFileBytes / (1024 * 1024)} MB.", "file");
                }

                if (requestDto.DurationSeconds is <= 0 or > MaxDurationSeconds)
                {
                    return NotValid<long>("The duration is not valid.", "durationSeconds");
                }

                var thumbnailError = requestDto.Thumbnail is null ? null : await CheckThumbnailAsync(requestDto.Thumbnail);
                if (thumbnailError is not null)
                {
                    return NotValid<long>(thumbnailError, "thumbnail");
                }

                var part = requestDto.Part is null ? null : CleanPart(requestDto.Part);
                if (requestDto.Part is not null && part is null)
                {
                    return NotValid<long>($"A part needs its number (1 to its count), a count of 2 to {MaxParts} and a title of at most {PartTitleLength} characters without < or >.", "part");
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var tutorial = await uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Id == requestDto.TutorialId)
                    .Select(t => new { t.Id, t.Title, t.Description, t.Keywords }).FirstOrDefaultAsync();
                if (tutorial is null)
                {
                    return NotValid<long>("Tutorial not found.", "tutorialId");
                }

                if (part is not null)
                {
                    // One live video per part, and one series per tutorial: a part is made again only after the old one is
                    // rejected or deleted.
                    var others = await uow.GetRepository<TutorialVideo>()
                        .GetManyQueryable(t => t.TutorialId == tutorial.Id && t.PartNumber != null && t.Status != TutorialVideoStatus.Rejected)
                        .Select(t => new { t.PartNumber, t.PartCount }).ToListAsync();
                    if (others.Exists(t => t.PartNumber == part.Number))
                    {
                        return NotValid<long>($"Part {part.Number} of this tutorial is already uploaded; reject or delete it first.", "part");
                    }

                    if (others.Exists(t => t.PartCount != part.Count))
                    {
                        return NotValid<long>($"This tutorial's series has {others[0].PartCount} parts.", "part");
                    }
                }

                // What the bot left out comes from the tutorial: its title, its description with a link to the page, its keywords.
                TutorialVideo video = new()
                {
                    TutorialId = tutorial.Id,
                    DurationSeconds = requestDto.DurationSeconds,
                    PartNumber = part?.Number,
                    PartCount = part?.Count,
                    PartTitle = part?.Title,
                    AfterHeading = part?.AfterHeading,
                    FileSize = file.Length,
                    Title = Cut(tutorial.Title, TitleLength),
                    Description = Cut($"{tutorial.Description}\n\nRead the full lesson on GamaTrain: {TutorialUrl(tutorial.Id, tutorial.Title)}".Trim(), DescriptionLength),
                    Tags = string.Join('\n', FitTags(SplitKeywords(tutorial.Keywords))),
                    CategoryId = EducationCategory,
                    Language = "en",
                    CreationUserId = userId,
                    CreationDate = DateTimeOffset.UtcNow,
                };
                var errors = Apply(video, requestDto.Metadata);
                if (errors is not null)
                {
                    return new(OperationResult.NotValid) { Errors = errors };
                }

                var upload = await fileService.Value.CreateFileAsync(new() { File = file, ContainerType = ContainerType.TutorialVideo });
                if (string.IsNullOrEmpty(upload.Data))
                {
                    return new(OperationResult.Failed) { Errors = upload.Errors ?? [new() { Message = "The video could not be stored." }] };
                }

                video.FileId = upload.Data;
                if (requestDto.Thumbnail is not null)
                {
                    var cover = await fileService.Value.CreateFileAsync(new() { File = requestDto.Thumbnail, ContainerType = ContainerType.TutorialVideo });
                    video.ThumbnailFileId = string.IsNullOrEmpty(cover.Data) ? null : cover.Data;
                }

                uow.GetRepository<TutorialVideo>().Add(video);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = video.Id };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> UpdateAsync(long id, [NotNull] TutorialVideoEditDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var video = await uow.GetRepository<TutorialVideo>().GetAsync(id);
                if (video is null)
                {
                    return NotFound<bool>();
                }

                if (video.Status == TutorialVideoStatus.Uploading)
                {
                    return NotValid<bool>("The video is being uploaded to YouTube; change it once it is published.", "status");
                }

                var errors = Apply(video, requestDto);
                if (errors is not null)
                {
                    return new(OperationResult.NotValid) { Errors = errors };
                }

                // A published video is changed on YouTube first; when YouTube refuses, nothing is saved here.
                if (video.Status == TutorialVideoStatus.Published && !string.IsNullOrEmpty(video.YouTubeVideoId))
                {
                    var update = await videoHostFactory.Value.GetProvider(VideoHostType.YouTube)!.UpdateAsync(video.YouTubeVideoId, Metadata(video), CancellationToken.None);
                    if (update.OperationResult != OperationResult.Succeeded)
                    {
                        return new(update.OperationResult) { Errors = update.Errors };
                    }
                }

                _ = await uow.SaveChangesAsync();
                await cacheProvider.Value.RemoveAsync(SearchService.TutorialCacheKey(video.TutorialId));
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> ApproveAsync(long id, long reviewerUserId, [NotNull] TutorialVideoEditDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var video = await uow.GetRepository<TutorialVideo>().GetAsync(id);
                if (video is null)
                {
                    return NotFound<bool>();
                }

                if (video.Status != TutorialVideoStatus.Pending && video.Status != TutorialVideoStatus.Rejected)
                {
                    return NotValid<bool>("Only a video waiting for review (or a rejected one) can be approved.", "status");
                }

                var errors = Apply(video, requestDto);
                if (errors is not null)
                {
                    return new(OperationResult.NotValid) { Errors = errors };
                }

                video.Status = TutorialVideoStatus.Approved;
                video.ReviewUserId = reviewerUserId;
                video.ReviewDate = DateTimeOffset.UtcNow;
                video.ReviewNote = null;
                video.PublishError = null;
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (DbUpdateConcurrencyException)
            {
                return NotValid<bool>("The video changed meanwhile; reload it.", "status");
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> RejectAsync(long id, long reviewerUserId, string? note)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var video = await uow.GetRepository<TutorialVideo>().GetAsync(id);
                if (video is null)
                {
                    return NotFound<bool>();
                }

                if (video.Status != TutorialVideoStatus.Pending && video.Status != TutorialVideoStatus.Approved)
                {
                    return NotValid<bool>("Only a video that isn't on YouTube yet can be rejected.", "status");
                }

                video.Status = TutorialVideoStatus.Rejected;
                video.ReviewUserId = reviewerUserId;
                video.ReviewDate = DateTimeOffset.UtcNow;
                video.ReviewNote = Cut(note?.Trim(), 1000);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (DbUpdateConcurrencyException)
            {
                return NotValid<bool>("The video changed meanwhile; reload it.", "status");
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> RetryAsync(long id)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var video = await uow.GetRepository<TutorialVideo>().GetAsync(id);
                if (video is null)
                {
                    return NotFound<bool>();
                }

                var stuck = video.Status == TutorialVideoStatus.Uploading && video.UploadStartDate < DateTimeOffset.UtcNow - StuckUpload;
                if (video.Status != TutorialVideoStatus.Failed && !stuck)
                {
                    return NotValid<bool>("Only a failed upload can be tried again.", "status");
                }

                if (string.IsNullOrEmpty(video.FileId))
                {
                    return NotValid<bool>("The video's file is gone; the bot has to upload it again.", "status");
                }

                video.Status = TutorialVideoStatus.Approved;
                video.UploadStartDate = null;
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (DbUpdateConcurrencyException)
            {
                return NotValid<bool>("The video changed meanwhile; reload it.", "status");
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> DeleteAsync(long id)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<TutorialVideo>();
                var video = await repository.GetAsync(id);
                if (video is null)
                {
                    return NotFound<bool>();
                }

                if (video.Status == TutorialVideoStatus.Uploading || video.Status == TutorialVideoStatus.Published)
                {
                    return NotValid<bool>("A video on YouTube (or being uploaded) can't be deleted here.", "status");
                }

                var fileId = video.FileId;
                var thumbnailFileId = video.ThumbnailFileId;
                repository.Remove(video);
                _ = await uow.SaveChangesAsync();
                await RemoveFileAsync(fileId);
                await RemoveFileAsync(thumbnailFileId);
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> SetThumbnailAsync(long id, [NotNull] IFormFile file)
        {
            try
            {
                var error = await CheckThumbnailAsync(file);
                if (error is not null)
                {
                    return NotValid<bool>(error, "file");
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var video = await uow.GetRepository<TutorialVideo>().GetAsync(id);
                if (video is null)
                {
                    return NotFound<bool>();
                }

                if (video.Status == TutorialVideoStatus.Uploading)
                {
                    return NotValid<bool>("The video is being uploaded to YouTube; change the cover once it is published.", "status");
                }

                // A published video's thumbnail is replaced on YouTube first; when YouTube refuses, nothing is saved here.
                if (video.Status == TutorialVideoStatus.Published && !string.IsNullOrEmpty(video.YouTubeVideoId))
                {
                    await using var content = file.OpenReadStream();
                    var set = await videoHostFactory.Value.GetProvider(VideoHostType.YouTube)!
                        .SetThumbnailAsync(video.YouTubeVideoId, content, ThumbnailContentType(file.FileName), CancellationToken.None);
                    if (set.OperationResult != OperationResult.Succeeded)
                    {
                        return new(set.OperationResult) { Errors = set.Errors };
                    }
                }

                var upload = await fileService.Value.CreateFileAsync(new() { File = file, ContainerType = ContainerType.TutorialVideo });
                if (string.IsNullOrEmpty(upload.Data))
                {
                    return new(OperationResult.Failed) { Errors = upload.Errors ?? [new() { Message = "The cover could not be stored." }] };
                }

                var old = video.ThumbnailFileId;
                video.ThumbnailFileId = upload.Data;
                video.ThumbnailError = null;
                _ = await uow.SaveChangesAsync();
                await RemoveFileAsync(old);
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task PublishApprovedAsync()
        {
            try
            {
                var provider = videoHostFactory.Value.GetProvider(VideoHostType.YouTube);
                if (provider is null || !provider.IsConfigured)
                {
                    return;
                }

                // The API project's daily quota (about 6 uploads); the setting keeps room for edits.
                var perDay = configuration.Value.GetValue<int?>("VideoHost:YouTube:MaxUploadsPerDay") ?? DefaultUploadsPerDay;
                var since = DateTimeOffset.UtcNow.AddDays(-1);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var started = await uow.GetRepository<TutorialVideo>().GetManyQueryable(t => t.UploadStartDate >= since).CountAsync();

                // A series goes up in order: a part waits until every earlier part of its tutorial is on YouTube, so part 2
                // is never public (on the page, in the playlist, on Telegram) before part 1.
                var videos = uow.GetRepository<TutorialVideo>().GetManyQueryable(t => true);
                var ids = await uow.GetRepository<TutorialVideo>().GetManyQueryable(t => t.Status == TutorialVideoStatus.Approved
                        && (t.PartNumber == null || t.PartNumber == 1
                            || videos.Count(o => o.TutorialId == t.TutorialId && o.PartNumber < t.PartNumber && o.Status == TutorialVideoStatus.Published) >= t.PartNumber - 1))
                    .OrderBy(t => t.ReviewDate).ThenBy(t => t.PartNumber).Select(t => t.Id).Take(Math.Max(perDay - started, 0)).ToListAsync();
                foreach (var id in ids)
                {
                    await PublishAsync(provider, id);
                }

                await ArrangePlaylistsAsync(provider);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
            }
        }

        internal static string TutorialUrl(long id, string? title) =>
            $"{ExamWordDocumentBuilder.GamatrainWebsiteUrl}/tutorial/{id.ToString(CultureInfo.InvariantCulture)}/{PastPaperOutput.TitleUrl(title)}";

        /// <summary>The tags as stored (one per line).</summary>
        internal static List<string> TagsOf(string? tags) => [.. (tags ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

        /// <summary>Applies the given fields after checking them against YouTube's rules; answers the errors, or null.</summary>
        internal static List<Error>? Apply(TutorialVideo video, TutorialVideoEditDto edit)
        {
            List<Error> errors = [];
            if (edit.Title is not null)
            {
                var title = Collapse(edit.Title);
                if (title.Length == 0 || title.Length > TitleLength || HasAngleBrackets(title))
                {
                    errors.Add(new() { Message = $"The title is required, at most {TitleLength} characters, without < or >.", Reference = "title" });
                }

                video.Title = title;
            }

            if (edit.Description is not null)
            {
                var description = edit.Description.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
                if (description.Length > DescriptionLength || HasAngleBrackets(description))
                {
                    errors.Add(new() { Message = $"The description is at most {DescriptionLength} characters, without < or >.", Reference = "description" });
                }

                video.Description = description;
            }

            if (edit.Tags is not null)
            {
                var tags = edit.Tags.Select(Collapse).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (tags.Exists(t => HasAngleBrackets(t) || t.Contains(',', StringComparison.Ordinal)) || TagsSize(tags) > TagsLength)
                {
                    errors.Add(new() { Message = $"The tags are at most {TagsLength} characters together, without < > or commas.", Reference = "tags" });
                }

                video.Tags = string.Join('\n', tags);
            }

            if (edit.CategoryId is not null)
            {
                if (!CategoryRegex().IsMatch(edit.CategoryId))
                {
                    errors.Add(new() { Message = "The category is YouTube's category number.", Reference = "categoryId" });
                }

                video.CategoryId = edit.CategoryId;
            }

            if (edit.Language is not null)
            {
                if (!LanguageRegex().IsMatch(edit.Language))
                {
                    errors.Add(new() { Message = "The language is a language code such as en or en-GB.", Reference = "language" });
                }

                video.Language = edit.Language;
            }

            if (edit.Privacy is not null)
            {
                video.Privacy = edit.Privacy;
            }

            if (edit.MadeForKids is bool kids)
            {
                video.MadeForKids = kids;
            }

            return errors.Count == 0 ? null : errors;
        }

        /// <summary>The structured data's duration (ISO 8601), e.g. <c>PT3M27S</c>.</summary>
        internal static string IsoDuration(int seconds)
        {
            var time = TimeSpan.FromSeconds(seconds);
            var hours = (int)time.TotalHours;
            return string.Create(CultureInfo.InvariantCulture, $"PT{(hours > 0 ? $"{hours}H" : string.Empty)}{(time.Minutes > 0 ? $"{time.Minutes}M" : string.Empty)}{time.Seconds}S");
        }

        // YouTube counts a tag with a space as quoted (two more characters) and a comma between tags.
        private static int TagsSize(List<string> tags) =>
            tags.Sum(t => t.Length + (t.Contains(' ', StringComparison.Ordinal) ? 2 : 0)) + Math.Max(tags.Count - 1, 0);

        private static List<string> FitTags(string[] tags)
        {
            List<string> fitted = [];
            var usable = tags.Select(Collapse).Where(t => t.Length > 0 && !HasAngleBrackets(t) && !t.Contains(',', StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            fitted.AddRange(usable.Where(tag => TagsSize([.. fitted, tag]) <= TagsLength));
            return fitted;
        }

        private static string[] SplitKeywords(string? keywords) =>
            (keywords ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private static bool HasAngleBrackets(string text) => text.Contains('<', StringComparison.Ordinal) || text.Contains('>', StringComparison.Ordinal);

        private static string Collapse(string text) => WhitespaceRegex().Replace(text, " ").Trim();

        private static string? Cut(string? text, int length)
        {
            var clean = text?.Replace("<", string.Empty, StringComparison.Ordinal).Replace(">", string.Empty, StringComparison.Ordinal);
            return clean is null || clean.Length <= length ? clean : clean[..length].TrimEnd();
        }

        private static VideoMetadataDto Metadata(TutorialVideo video) => new()
        {
            Title = video.Title ?? string.Empty,
            Description = video.Description,
            Tags = TagsOf(video.Tags),
            CategoryId = video.CategoryId ?? EducationCategory,
            Privacy = video.Privacy,
            MadeForKids = video.MadeForKids,
            Language = video.Language ?? "en",
        };

        private static TutorialVideoDto ToDto(TutorialVideo video, string? tutorialTitle, TutorialStatus? tutorialStatus) => new()
        {
            Id = video.Id,
            TutorialId = video.TutorialId,
            TutorialTitle = tutorialTitle,
            TutorialUrl = TutorialUrl(video.TutorialId, tutorialTitle),
            TutorialStatus = tutorialStatus,
            Status = video.Status,
            Title = video.Title,
            Description = video.Description,
            Tags = TagsOf(video.Tags),
            CategoryId = video.CategoryId,
            Privacy = video.Privacy,
            MadeForKids = video.MadeForKids,
            Language = video.Language,
            DurationSeconds = video.DurationSeconds,
            Part = PartOf(video),
            FileSize = video.FileSize,
            ReviewNote = video.ReviewNote,
            YouTubeVideoId = video.YouTubeVideoId,
            YouTubeUrl = string.IsNullOrEmpty(video.YouTubeVideoId) ? null : $"https://www.youtube.com/watch?v={video.YouTubeVideoId}",
            PublishError = video.PublishError,
            ThumbnailError = video.ThumbnailError,
            InPlaylist = !string.IsNullOrEmpty(video.YouTubePlaylistItemId),
            PlaylistError = video.PlaylistError,
            CreationDate = video.CreationDate,
            ReviewDate = video.ReviewDate,
            PublishDate = video.PublishDate,
        };

        internal static TutorialVideoPartDto? PartOf(TutorialVideo video) => video.PartNumber is int number && video.PartCount is int count
            ? new()
            {
                Number = number,
                Count = count,
                Title = video.PartTitle,
                AfterHeading = video.AfterHeading,
                PlaylistUrl = PlaylistUrl(video.SeriesPlaylistId),
                InPlaylist = !string.IsNullOrEmpty(video.SeriesPlaylistItemId),
            }
            : null;

        internal static string? PlaylistUrl(string? playlistId) => string.IsNullOrEmpty(playlistId) ? null : $"https://www.youtube.com/playlist?list={playlistId}";

        /// <summary>The series playlist's name and description: the tutorial's title and how many parts it has.</summary>
        internal static VideoPlaylistDto SeriesPlaylistOf(string? tutorialTitle, int partCount, string tutorialUrl)
        {
            var title = Collapse(tutorialTitle ?? string.Empty);
            var suffix = string.Create(CultureInfo.InvariantCulture, $" ({partCount} parts)");
            return new()
            {
                Title = Cut(title.Length == 0 ? "Lesson" : title, PlaylistTitleLength - suffix.Length) + suffix,
                Description = Cut($"All {partCount.ToString(CultureInfo.InvariantCulture)} parts of the lesson, in order. Read the full lesson on GamaTrain: {tutorialUrl}", DescriptionLength),
                Privacy = VideoPrivacy.Public,
            };
        }

        /// <summary>The description with a link to the series playlist added at its end (once; never past YouTube's limit).</summary>
        internal static string? WithPlaylistLink(string? description, string playlistUrl)
        {
            var text = description ?? string.Empty;
            if (text.Contains(playlistUrl, StringComparison.Ordinal))
            {
                return description;
            }

            var line = $"Watch all parts: {playlistUrl}";
            var room = DescriptionLength - line.Length - 2;
            if (room < 0)
            {
                return description;
            }

            var kept = text.Length > room ? text[..room].TrimEnd() : text;
            return $"{kept}\n\n{line}".Trim();
        }

        /// <summary>The part with its title and heading tidied, or null when it doesn't hold together.</summary>
        internal static TutorialVideoPartDto? CleanPart(TutorialVideoPartDto part)
        {
            var title = Collapse(part.Title ?? string.Empty);
            if (part.Count is < 2 or > MaxParts || part.Number < 1 || part.Number > part.Count
                || title.Length == 0 || title.Length > PartTitleLength || HasAngleBrackets(title))
            {
                return null;
            }

            // A heading is the tutorial's own text, only used to place the video; one too long is cut, not refused.
            var heading = Collapse(part.AfterHeading ?? string.Empty);
            return new()
            {
                Number = part.Number,
                Count = part.Count,
                Title = title,
                AfterHeading = heading.Length == 0 ? null : heading[..Math.Min(heading.Length, AfterHeadingLength)].TrimEnd(),
            };
        }

        private static ResultData<T> NotFound<T>() => new(OperationResult.NotFound) { Errors = [new() { Message = "Video not found." }] };

        private static ResultData<T> NotValid<T>(string message, string reference) =>
            new(OperationResult.NotValid) { Errors = [new() { Message = message, Reference = reference }] };

        [GeneratedRegex(@"^\d{1,4}$")]
        private static partial Regex CategoryRegex();

        [GeneratedRegex(@"^[a-z]{2,3}(-[A-Za-z0-9]{2,8})?$")]
        private static partial Regex LanguageRegex();

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRegex();

        private async Task PublishAsync(IVideoHostProvider provider, long id)
        {
            // Claimed by moving it to Uploading in its own save: the status is a concurrency token, so a second run that
            // loaded the same row fails here instead of uploading the video twice.
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var video = await uow.GetRepository<TutorialVideo>().GetAsync(id);
            if (video is null || video.Status != TutorialVideoStatus.Approved)
            {
                return;
            }

            video.Status = TutorialVideoStatus.Uploading;
            video.UploadStartDate = DateTimeOffset.UtcNow;
            try
            {
                _ = await uow.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                return;
            }

            ResultData<string> upload;
            try
            {
                if (video.PartNumber is not null)
                {
                    await PrepareSeriesAsync(provider, uow, video);
                }

                upload = await UploadAsync(provider, video);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                upload = new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }

            if (upload.OperationResult == OperationResult.Succeeded && !string.IsNullOrEmpty(upload.Data))
            {
                var fileId = video.FileId;
                video.Status = TutorialVideoStatus.Published;
                video.YouTubeVideoId = upload.Data;
                video.PublishDate = DateTimeOffset.UtcNow;
                video.PublishError = null;
                video.FileId = null;
                _ = await uow.SaveChangesAsync();
                await RemoveFileAsync(fileId);
                await cacheProvider.Value.RemoveAsync(SearchService.TutorialCacheKey(video.TutorialId));

                // The cover goes up after the video; a refusal (e.g. a channel that isn't verified) never undoes the publish.
                if (!string.IsNullOrEmpty(video.ThumbnailFileId))
                {
                    var cover = await PushStoredThumbnailAsync(provider, video.YouTubeVideoId, video.ThumbnailFileId);
                    video.ThumbnailError = cover.OperationResult == OperationResult.Succeeded ? null : Cut(string.Join(" ", cover.Errors?.Select(t => t.Message) ?? []), 1000);
                    _ = await uow.SaveChangesAsync();
                }

                if (video.SeriesPlaylistId is not null && video.Privacy == VideoPrivacy.Public)
                {
                    await AddToSeriesAsync(provider, uow, video);
                }

                return;
            }

            video.Status = TutorialVideoStatus.Failed;
            video.PublishError = Cut(string.Join(" ", upload.Errors?.Select(t => t.Message) ?? []), 1000);
            _ = await uow.SaveChangesAsync();
        }

        // Playlists: each public video goes into its subject's playlist (made on first use, private), a playlist with enough
        // videos goes public, and its level's channel section is saved with the level's public playlists. Videos published
        // before playlists existed are picked up the same way. A refusal never touches the video's publish; it is kept as
        // the reason and tried again a day later.
        private async Task ArrangePlaylistsAsync(IVideoHostProvider provider)
        {
            var retryBefore = DateTimeOffset.UtcNow - PlaylistRetry;
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var videoIds = await uow.GetRepository<TutorialVideo>().GetManyQueryable(t => t.Status == TutorialVideoStatus.Published
                    && t.YouTubeVideoId != null && t.YouTubePlaylistItemId == null && t.Privacy == VideoPrivacy.Public
                    && (t.PlaylistAttemptDate == null || t.PlaylistAttemptDate < retryBefore))
                .OrderBy(t => t.PublishDate).Select(t => t.Id).Take(PlaylistWorkPerRun).ToListAsync();
            foreach (var id in videoIds)
            {
                await AddToPlaylistAsync(provider, id);
            }

            // A part YouTube didn't add to its series playlist right after its upload.
            var partIds = await uow.GetRepository<TutorialVideo>().GetManyQueryable(t => t.Status == TutorialVideoStatus.Published
                    && t.YouTubeVideoId != null && t.SeriesPlaylistId != null && t.SeriesPlaylistItemId == null && t.Privacy == VideoPrivacy.Public
                    && (t.SeriesAttemptDate == null || t.SeriesAttemptDate < retryBefore))
                .OrderBy(t => t.TutorialId).ThenBy(t => t.PartNumber).Select(t => t.Id).Take(PlaylistWorkPerRun).ToListAsync();
            foreach (var id in partIds)
            {
                var partUow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var part = await partUow.GetRepository<TutorialVideo>().GetAsync(id);
                if (part is not null)
                {
                    await AddToSeriesAsync(provider, partUow, part);
                }
            }

            var playlistIds = await uow.GetRepository<TutorialVideoPlaylist, int>().GetManyQueryable(t => !t.IsPublic && t.VideoCount >= PlaylistPublicAt
                    && (t.PublishAttemptDate == null || t.PublishAttemptDate < retryBefore))
                .Select(t => t.Id).Take(PlaylistWorkPerRun).ToListAsync();
            foreach (var id in playlistIds)
            {
                await MakePlaylistPublicAsync(provider, id);
            }

            var levelIds = await uow.GetRepository<TutorialVideoChannelSection, int>().GetManyQueryable(t => t.Error != null && t.LastSyncDate < retryBefore)
                .Select(t => t.CurriculumQualificationId).Take(PlaylistWorkPerRun).ToListAsync();
            foreach (var id in levelIds)
            {
                await SaveChannelSectionAsync(provider, id);
            }
        }

        // A part's series playlist: the one an earlier part of the tutorial already has, else made now (public, named after the
        // tutorial). Its link goes at the end of the part's description before the upload, so every part points to all of
        // them. A refusal never stops the upload: the part goes up without the link.
        private async Task PrepareSeriesAsync(IVideoHostProvider provider, IUnitOfWork uow, TutorialVideo video)
        {
            var playlistId = video.SeriesPlaylistId ?? await uow.GetRepository<TutorialVideo>()
                .GetManyQueryable(t => t.TutorialId == video.TutorialId && t.Id != video.Id && t.SeriesPlaylistId != null)
                .Select(t => t.SeriesPlaylistId).FirstOrDefaultAsync();
            if (playlistId is null)
            {
                var title = await uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Id == video.TutorialId).Select(t => t.Title).FirstOrDefaultAsync();
                var created = await provider.CreatePlaylistAsync(SeriesPlaylistOf(title, video.PartCount ?? 0, TutorialUrl(video.TutorialId, title)), CancellationToken.None);
                if (created.OperationResult != OperationResult.Succeeded || string.IsNullOrEmpty(created.Data))
                {
                    Logger.Value.LogWarning("YouTube did not make the series playlist of tutorial {TutorialId}: {Reason}", video.TutorialId, Reasons(created.Errors));
                    return;
                }

                playlistId = created.Data;
            }

            video.SeriesPlaylistId = playlistId;
            video.Description = WithPlaylistLink(video.Description, PlaylistUrl(playlistId)!);
            _ = await uow.SaveChangesAsync();
        }

        private async Task AddToSeriesAsync(IVideoHostProvider provider, IUnitOfWork uow, TutorialVideo video)
        {
            var added = await provider.AddToPlaylistAsync(video.SeriesPlaylistId!, video.YouTubeVideoId!, CancellationToken.None);
            if (added.OperationResult == OperationResult.Succeeded && !string.IsNullOrEmpty(added.Data))
            {
                video.SeriesPlaylistItemId = added.Data;
                video.SeriesAttemptDate = null;
            }
            else
            {
                video.SeriesAttemptDate = DateTimeOffset.UtcNow;
                Logger.Value.LogWarning("YouTube did not add video {VideoId} to its series playlist: {Reason}", video.Id, Reasons(added.Errors));
            }

            _ = await uow.SaveChangesAsync();
        }

        private async Task AddToPlaylistAsync(IVideoHostProvider provider, long id)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var video = await uow.GetRepository<TutorialVideo>().GetAsync(id);
            if (video?.YouTubeVideoId is null || video.YouTubePlaylistItemId is not null)
            {
                return;
            }

            video.PlaylistAttemptDate = DateTimeOffset.UtcNow;
            var place = await uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Id == video.TutorialId)
                .Select(t => new { t.CurriculumQualificationId, t.CurriculumSyllabusId }).FirstOrDefaultAsync();
            if (place?.CurriculumQualificationId is not int levelId || place.CurriculumSyllabusId is not int subjectId)
            {
                video.PlaylistError = "The tutorial has no level and subject in the curriculum.";
                _ = await uow.SaveChangesAsync();
                return;
            }

            var playlists = uow.GetRepository<TutorialVideoPlaylist, int>();
            var playlist = await playlists.GetManyQueryable(t => t.CurriculumSyllabusId == subjectId, tracking: true).FirstOrDefaultAsync();
            if (playlist is null)
            {
                // Saved as soon as YouTube made it, so a failure further on never makes a second playlist for the subject.
                var created = await provider.CreatePlaylistAsync(await PlaylistOfAsync(uow, levelId, subjectId, VideoPrivacy.Private), CancellationToken.None);
                if (created.OperationResult != OperationResult.Succeeded || string.IsNullOrEmpty(created.Data))
                {
                    video.PlaylistError = Cut("YouTube did not make the subject's playlist: " + Reasons(created.Errors), 1000);
                    _ = await uow.SaveChangesAsync();
                    return;
                }

                playlist = new()
                {
                    CurriculumSyllabusId = subjectId,
                    CurriculumQualificationId = levelId,
                    YouTubePlaylistId = created.Data,
                    CreationDate = DateTimeOffset.UtcNow,
                };
                playlists.Add(playlist);
                _ = await uow.SaveChangesAsync();
            }

            var added = await provider.AddToPlaylistAsync(playlist.YouTubePlaylistId!, video.YouTubeVideoId, CancellationToken.None);
            if (added.OperationResult != OperationResult.Succeeded || string.IsNullOrEmpty(added.Data))
            {
                video.PlaylistError = Cut("YouTube did not add the video to its playlist: " + Reasons(added.Errors), 1000);
                _ = await uow.SaveChangesAsync();
                return;
            }

            video.YouTubePlaylistItemId = added.Data;
            video.PlaylistError = null;
            playlist.VideoCount++;
            _ = await uow.SaveChangesAsync();
            if (!playlist.IsPublic && playlist.VideoCount >= PlaylistPublicAt)
            {
                await MakePlaylistPublicAsync(provider, playlist.Id);
            }
        }

        private async Task MakePlaylistPublicAsync(IVideoHostProvider provider, int id)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var playlist = await uow.GetRepository<TutorialVideoPlaylist, int>().GetAsync(id);
            if (playlist is null || playlist.IsPublic)
            {
                return;
            }

            playlist.PublishAttemptDate = DateTimeOffset.UtcNow;
            var shown = await provider.UpdatePlaylistAsync(playlist.YouTubePlaylistId!,
                await PlaylistOfAsync(uow, playlist.CurriculumQualificationId, playlist.CurriculumSyllabusId, VideoPrivacy.Public), CancellationToken.None);
            playlist.IsPublic = shown.OperationResult == OperationResult.Succeeded;
            _ = await uow.SaveChangesAsync();
            if (playlist.IsPublic)
            {
                await SaveChannelSectionAsync(provider, playlist.CurriculumQualificationId);
            }
            else
            {
                Logger.Value.LogWarning("YouTube did not make playlist {PlaylistId} public: {Reason}", playlist.Id, Reasons(shown.Errors));
            }
        }

        // The level's section shows its public playlists in the curriculum's subject order.
        private async Task SaveChannelSectionAsync(IVideoHostProvider provider, int levelId)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var sections = uow.GetRepository<TutorialVideoChannelSection, int>();
            var section = await sections.GetManyQueryable(t => t.CurriculumQualificationId == levelId, tracking: true).FirstOrDefaultAsync();
            if (section is null)
            {
                section = new() { CurriculumQualificationId = levelId };
                sections.Add(section);
            }

            var playlistIds = await uow.GetRepository<TutorialVideoPlaylist, int>().GetManyQueryable(t => t.CurriculumQualificationId == levelId && t.IsPublic)
                .Join(uow.GetRepository<Domain.Entity.Curriculum.CurriculumSyllabus, int>().GetManyQueryable(), t => t.CurriculumSyllabusId, t => t.Id, (playlist, subject) => new { playlist.YouTubePlaylistId, subject.ListOrder, subject.Id })
                .OrderBy(t => t.ListOrder).ThenBy(t => t.Id).Select(t => t.YouTubePlaylistId!).ToListAsync();
            var level = await uow.GetRepository<Domain.Entity.Curriculum.CurriculumQualification, int>().GetManyQueryable(t => t.Id == levelId).Select(t => t.Name).FirstOrDefaultAsync();
            var saved = await provider.SaveChannelSectionAsync(section.YouTubeSectionId, Cut(level, 100) ?? "Lessons", playlistIds, CancellationToken.None);
            if (saved.OperationResult == OperationResult.Succeeded && !string.IsNullOrEmpty(saved.Data))
            {
                section.YouTubeSectionId = saved.Data;
                section.Error = null;
            }
            else
            {
                section.Error = Cut(Reasons(saved.Errors), 1000) ?? "YouTube did not save the section.";
            }

            section.LastSyncDate = DateTimeOffset.UtcNow;
            _ = await uow.SaveChangesAsync();
        }

        // "{level} · {subject}": the same subject name can be in two levels (Physics in middle and high school).
        private static async Task<VideoPlaylistDto> PlaylistOfAsync(IUnitOfWork uow, int levelId, int subjectId, VideoPrivacy privacy)
        {
            var level = await uow.GetRepository<Domain.Entity.Curriculum.CurriculumQualification, int>().GetManyQueryable(t => t.Id == levelId).Select(t => t.Name).FirstOrDefaultAsync();
            var subject = await uow.GetRepository<Domain.Entity.Curriculum.CurriculumSyllabus, int>().GetManyQueryable(t => t.Id == subjectId).Select(t => t.Name).FirstOrDefaultAsync();
            return PlaylistOf(level, subject, privacy);
        }

        internal static VideoPlaylistDto PlaylistOf(string? level, string? subject, VideoPrivacy privacy)
        {
            var name = string.Join(" · ", new[] { level, subject }.Select(t => Collapse(t ?? string.Empty)).Where(t => t.Length > 0));
            return new()
            {
                Title = Cut(name.Length == 0 ? "Lessons" : name, PlaylistTitleLength)!,
                Description = Cut($"Video lessons for {(name.Length == 0 ? "this subject" : name)} from Gamatrain. Read every lesson, practise with exams and past papers: {ExamWordDocumentBuilder.GamatrainWebsiteUrl}", DescriptionLength),
                Privacy = privacy,
            };
        }

        private static string Reasons(IEnumerable<Error>? errors) => string.Join(" ", errors?.Select(t => t.Message) ?? []);

        private async Task<ResultData<string>> UploadAsync(IVideoHostProvider provider, TutorialVideo video)
        {
            var url = await fileService.Value.GetFileUrlAsync(new() { FileId = video.FileId, ContainerType = ContainerType.TutorialVideo });
            if (url is null)
            {
                return new(OperationResult.Failed) { Errors = [new() { Message = "The video's file could not be read from storage." }] };
            }

            var download = await webDownloadProvider.Value.DownloadAsync(url, MaxFileBytes, CancellationToken.None);
            if (download.Data is null)
            {
                return new(OperationResult.Failed) { Errors = download.Errors ?? [new() { Message = "The video's file could not be read from storage." }] };
            }

            using MemoryStream content = new(download.Data, writable: false);
            return await provider.UploadAsync(new() { Content = content, ContentType = "video/mp4", Metadata = Metadata(video) }, CancellationToken.None);
        }

        // A JPEG or PNG by its own bytes (not only its name), at most YouTube's 2 MB.
        internal static async Task<string?> CheckThumbnailAsync(IFormFile file)
        {
            var extension = Path.GetExtension(file.FileName).ToUpperInvariant();
            if (file.Length == 0 || extension is not (".JPG" or ".JPEG" or ".PNG"))
            {
                return "The cover must be a JPEG or PNG image.";
            }

            if (file.Length > MaxThumbnailBytes)
            {
                return $"The cover is larger than {MaxThumbnailBytes / (1024 * 1024)} MB.";
            }

            var head = new byte[4];
            await using var stream = file.OpenReadStream();
            var read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false);
            var isJpeg = read >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
            var isPng = read == 4 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47;
            var matches = extension == ".PNG" ? isPng : isJpeg;
            return matches ? null : "The cover must be a JPEG or PNG image.";
        }

        private static string ThumbnailContentType(string fileName) =>
            string.Equals(Path.GetExtension(fileName), ".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";

        private async Task<ResultData<bool>> PushStoredThumbnailAsync(IVideoHostProvider provider, string youTubeVideoId, string thumbnailFileId)
        {
            try
            {
                var url = await fileService.Value.GetFileUrlAsync(new() { FileId = thumbnailFileId, ContainerType = ContainerType.TutorialVideo });
                if (url is null)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = "The cover could not be read from storage." }] };
                }

                var download = await webDownloadProvider.Value.DownloadAsync(url, MaxThumbnailBytes, CancellationToken.None);
                if (download.Data is null)
                {
                    return new(OperationResult.Failed) { Errors = download.Errors ?? [new() { Message = "The cover could not be read from storage." }] };
                }

                using MemoryStream content = new(download.Data, writable: false);
                return await provider.SetThumbnailAsync(youTubeVideoId, content, ThumbnailContentType(thumbnailFileId), CancellationToken.None);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        private async Task RemoveFileAsync(string? fileId)
        {
            if (string.IsNullOrEmpty(fileId))
            {
                return;
            }

            var removed = await fileService.Value.RemoveFileAsync(new() { FileId = fileId, ContainerType = ContainerType.TutorialVideo });
            if (removed.OperationResult != OperationResult.Succeeded)
            {
                Logger.Value.LogWarning("Tutorial video file {FileId} could not be removed from storage.", fileId);
            }
        }
    }
}
