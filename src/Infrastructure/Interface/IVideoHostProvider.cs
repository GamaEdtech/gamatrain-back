namespace GamaEdtech.Infrastructure.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Provider.Video;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>Publishes videos on a video host (YouTube today) on the website's own channel.</summary>
    [Injectable]
    public interface IVideoHostProvider : IProvider<VideoHostType>
    {
        /// <summary>Whether the host's credentials are configured; nothing is uploaded until they are.</summary>
        bool IsConfigured { get; }

        /// <summary>Uploads the video with its metadata; answers the host's video id.</summary>
        Task<ResultData<string>> UploadAsync([NotNull] VideoUploadRequestDto requestDto, CancellationToken cancellationToken);

        /// <summary>Replaces a published video's metadata on the host.</summary>
        Task<ResultData<bool>> UpdateAsync([NotNull] string videoId, [NotNull] VideoMetadataDto metadata, CancellationToken cancellationToken);

        /// <summary>Sets a published video's custom thumbnail (JPEG or PNG, at most 2 MB).</summary>
        Task<ResultData<bool>> SetThumbnailAsync([NotNull] string videoId, [NotNull] Stream content, [NotNull] string contentType, CancellationToken cancellationToken);

        /// <summary>Makes a playlist on the channel; answers the host's playlist id.</summary>
        Task<ResultData<string>> CreatePlaylistAsync([NotNull] VideoPlaylistDto playlist, CancellationToken cancellationToken);

        /// <summary>Replaces a playlist's title, description and privacy.</summary>
        Task<ResultData<bool>> UpdatePlaylistAsync([NotNull] string playlistId, [NotNull] VideoPlaylistDto playlist, CancellationToken cancellationToken);

        /// <summary>Adds a video at the end of a playlist; answers the host's id of the playlist entry.</summary>
        Task<ResultData<string>> AddToPlaylistAsync([NotNull] string playlistId, [NotNull] string videoId, CancellationToken cancellationToken);

        /// <summary>Makes (no <paramref name="sectionId"/>) or replaces a section of the channel page that shows these playlists,
        /// in this order; answers the host's section id.</summary>
        Task<ResultData<string>> SaveChannelSectionAsync(string? sectionId, [NotNull] string title, [NotNull] IReadOnlyList<string> playlistIds, CancellationToken cancellationToken);
    }
}
