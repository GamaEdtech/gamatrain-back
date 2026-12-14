namespace GamaEdtech.Data.Dto.Provider.Video
{
    using GamaEdtech.Domain.Enumeration;

    /// <summary>What the video host shows for a playlist.</summary>
    public sealed class VideoPlaylistDto
    {
        public required string Title { get; set; }

        public string? Description { get; set; }

        public required VideoPrivacy Privacy { get; set; }
    }
}
