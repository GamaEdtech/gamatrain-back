namespace GamaEdtech.Data.Dto.Content
{
    using GamaEdtech.Domain.Enumeration;

    public sealed class DownloadContentRequestDto
    {
        public required long UserId { get; set; }

        public required long Id { get; set; }

        /// <summary>Which content this is (only past paper files are delivered).</summary>
        public required DownloadContentType ContentType { get; set; }

        /// <summary>gama-api's own file-type discriminator: pdf/word/answer/extra, set from <see cref="FileId"/> for the legacy route only.</summary>
        public string? FileType { get; set; }

        /// <summary>The past paper file (<c>PastPaperFiles.Id</c>) the caller asked for. On the legacy route it is turned into
        /// gama-api's <see cref="FileType"/>/<see cref="ExtraId"/> before gama-api is asked.</summary>
        public long? FileId { get; set; }

        public long? ExtraId { get; set; }
    }
}
