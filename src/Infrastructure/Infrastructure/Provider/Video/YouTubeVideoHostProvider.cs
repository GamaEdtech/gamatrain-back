namespace GamaEdtech.Infrastructure.Provider.Video
{
    using System;
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Data.Dto.Provider.Video;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Google.Apis.Auth.OAuth2;
    using Google.Apis.Auth.OAuth2.Flows;
    using Google.Apis.Auth.OAuth2.Responses;
    using Google.Apis.Services;
    using Google.Apis.Upload;
    using Google.Apis.YouTube.v3;
    using Google.Apis.YouTube.v3.Data;

    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Uploads to the website's YouTube channel through the YouTube Data API, signed in as the channel by a refresh token
    /// (<c>VideoHost:YouTube:ClientId</c>, <c>ClientSecret</c>, <c>RefreshToken</c>; set only in a server's own settings,
    /// never in a tracked file). An upload costs about 1,600 of the project's 10,000 daily quota units, an update 50, and each
    /// playlist or channel-section call 50.
    /// Until Google audits the API project, YouTube keeps every video it uploads private, whatever privacy is asked.
    /// </summary>
    public sealed class YouTubeVideoHostProvider(Lazy<IConfiguration> configuration, Lazy<ILogger<YouTubeVideoHostProvider>> logger) : IVideoHostProvider
    {
        private const string ApplicationName = "GamaTrain";
        private const string Parts = "snippet,status";
        private const string PlaylistParts = "snippet,status";
        private const string SectionParts = "snippet,contentDetails";

        public VideoHostType ProviderType => VideoHostType.YouTube;

        public bool IsConfigured => !string.IsNullOrEmpty(Setting("ClientId")) && !string.IsNullOrEmpty(Setting("ClientSecret"))
            && !string.IsNullOrEmpty(Setting("RefreshToken"));

        public async Task<ResultData<string>> UploadAsync([NotNull] VideoUploadRequestDto requestDto, CancellationToken cancellationToken)
        {
            try
            {
                if (!IsConfigured)
                {
                    return NotConfigured<string>();
                }

                using var flow = Flow();
                using var service = Service(flow);
                var insert = service.Videos.Insert(ToVideo(requestDto.Metadata), Parts, requestDto.Content, requestDto.ContentType);
                insert.NotifySubscribers = true;
                var progress = await insert.UploadAsync(cancellationToken);
                if (progress.Status != UploadStatus.Completed || string.IsNullOrEmpty(insert.ResponseBody?.Id))
                {
                    logger.Value.LogException(progress.Exception ?? new InvalidOperationException("YouTube upload did not complete."));
                    return new(OperationResult.Failed) { Errors = [new() { Message = progress.Exception?.Message ?? "YouTube upload did not complete." }] };
                }

                return new(OperationResult.Succeeded) { Data = insert.ResponseBody.Id };
            }
            catch (Exception exc)
            {
                logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> UpdateAsync([NotNull] string videoId, [NotNull] VideoMetadataDto metadata, CancellationToken cancellationToken)
        {
            try
            {
                if (!IsConfigured)
                {
                    return NotConfigured<bool>();
                }

                using var flow = Flow();
                using var service = Service(flow);
                var video = ToVideo(metadata);
                video.Id = videoId;
                _ = await service.Videos.Update(video, Parts).ExecuteAsync(cancellationToken);
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<bool>> SetThumbnailAsync([NotNull] string videoId, [NotNull] Stream content, [NotNull] string contentType, CancellationToken cancellationToken)
        {
            try
            {
                if (!IsConfigured)
                {
                    return NotConfigured<bool>();
                }

                using var flow = Flow();
                using var service = Service(flow);
                var progress = await service.Thumbnails.Set(videoId, content, contentType).UploadAsync(cancellationToken);
                return progress.Status == UploadStatus.Completed
                    ? new(OperationResult.Succeeded) { Data = true }
                    : new(OperationResult.Failed) { Errors = [new() { Message = progress.Exception?.Message ?? "YouTube did not take the thumbnail." }] };
            }
            catch (Exception exc)
            {
                logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public Task<ResultData<string>> CreatePlaylistAsync([NotNull] VideoPlaylistDto playlist, CancellationToken cancellationToken) =>
            RunAsync(async service => (await service.Playlists.Insert(ToPlaylist(playlist), PlaylistParts).ExecuteAsync(cancellationToken)).Id);

        public Task<ResultData<bool>> UpdatePlaylistAsync([NotNull] string playlistId, [NotNull] VideoPlaylistDto playlist, CancellationToken cancellationToken) =>
            RunAsync(async service =>
            {
                var item = ToPlaylist(playlist);
                item.Id = playlistId;
                _ = await service.Playlists.Update(item, PlaylistParts).ExecuteAsync(cancellationToken);
                return true;
            });

        public Task<ResultData<string>> AddToPlaylistAsync([NotNull] string playlistId, [NotNull] string videoId, CancellationToken cancellationToken) =>
            RunAsync(async service =>
            {
                PlaylistItem item = new() { Snippet = new() { PlaylistId = playlistId, ResourceId = new() { Kind = "youtube#video", VideoId = videoId } } };
                return (await service.PlaylistItems.Insert(item, "snippet").ExecuteAsync(cancellationToken)).Id;
            });

        public Task<ResultData<string>> SaveChannelSectionAsync(string? sectionId, [NotNull] string title, [NotNull] IReadOnlyList<string> playlistIds, CancellationToken cancellationToken) =>
            RunAsync(async service =>
            {
                ChannelSection section = new()
                {
                    Id = sectionId,
                    Snippet = new() { Type = "multiplePlaylists", Title = title },
                    ContentDetails = new() { Playlists = [.. playlistIds] },
                };
                var saved = string.IsNullOrEmpty(sectionId)
                    ? await service.ChannelSections.Insert(section, SectionParts).ExecuteAsync(cancellationToken)
                    : await service.ChannelSections.Update(section, SectionParts).ExecuteAsync(cancellationToken);
                return saved.Id;
            });

        private static Playlist ToPlaylist(VideoPlaylistDto playlist) => new()
        {
            Snippet = new() { Title = playlist.Title, Description = playlist.Description ?? string.Empty, DefaultLanguage = "en" },
            Status = new() { PrivacyStatus = playlist.Privacy.Name.ToLowerInvariant() },
        };

        private static Video ToVideo(VideoMetadataDto metadata) => new()
        {
            Snippet = new()
            {
                Title = metadata.Title,
                Description = metadata.Description ?? string.Empty,
                Tags = [.. metadata.Tags],
                CategoryId = metadata.CategoryId,
                DefaultLanguage = metadata.Language,
                DefaultAudioLanguage = metadata.Language,
            },
            Status = new()
            {
                PrivacyStatus = metadata.Privacy.Name.ToLowerInvariant(),
                SelfDeclaredMadeForKids = metadata.MadeForKids,
                Embeddable = true,
            },
        };

        // One call on the channel: not configured, an answer without an id and an exception are failures with the reason.
        private async Task<ResultData<T>> RunAsync<T>(Func<YouTubeService, Task<T?>> call)
        {
            try
            {
                if (!IsConfigured)
                {
                    return NotConfigured<T>();
                }

                using var flow = Flow();
                using var service = Service(flow);
                var data = await call(service);
                return data is null || (data is string text && text.Length == 0)
                    ? new(OperationResult.Failed) { Errors = [new() { Message = "YouTube answered without an id." }] }
                    : new(OperationResult.Succeeded) { Data = data };
            }
            catch (Exception exc)
            {
                logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        private static ResultData<T> NotConfigured<T>() =>
            new(OperationResult.NotValid) { Errors = [new() { Message = "YouTube is not configured on this server." }] };

        private string? Setting(string name) => configuration.Value.GetValue<string>($"VideoHost:YouTube:{name}");

        private GoogleAuthorizationCodeFlow Flow() => new(new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = new() { ClientId = Setting("ClientId"), ClientSecret = Setting("ClientSecret") },
            Scopes = [YouTubeService.Scope.Youtube],
        });

        private YouTubeService Service(GoogleAuthorizationCodeFlow flow)
        {
            var credential = new UserCredential(flow, "channel", new TokenResponse { RefreshToken = Setting("RefreshToken") });
            return new(new BaseClientService.Initializer { HttpClientInitializer = credential, ApplicationName = ApplicationName });
        }
    }
}
