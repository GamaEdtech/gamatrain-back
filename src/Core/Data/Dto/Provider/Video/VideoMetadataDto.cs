namespace GamaEdtech.Data.Dto.Provider.Video
{
    using GamaEdtech.Domain.Enumeration;

    /// <summary>What the video host shows for a video: the fields an admin reviews before it is published.</summary>
    public sealed class VideoMetadataDto
    {
        public required string Title { get; set; }

        public string? Description { get; set; }

        public IReadOnlyList<string> Tags { get; set; } = [];

        public required string CategoryId { get; set; }

        public required VideoPrivacy Privacy { get; set; }

        public bool MadeForKids { get; set; }

        public required string Language { get; set; }
    }
}
