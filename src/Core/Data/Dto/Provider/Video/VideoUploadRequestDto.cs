namespace GamaEdtech.Data.Dto.Provider.Video
{
    public sealed class VideoUploadRequestDto
    {
        public required Stream Content { get; set; }

        public required string ContentType { get; set; }

        public required VideoMetadataDto Metadata { get; set; }
    }
}
