namespace GamaEdtech.Data.Dto.PastPaper
{
    public sealed record PaperDownloadLabelsDto(int? BoardId, int? ClassificationId, string? Classification, string FileType, string FileTypeName);
}
