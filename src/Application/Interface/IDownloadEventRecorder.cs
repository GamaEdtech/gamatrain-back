namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Domain.Entity;

    [Injectable]
    public interface IDownloadEventRecorder
    {
        Task<PaperDownloadLabelsDto> GetPaperLabelsAsync(PastPaperDownloadDto file);
        Task RecordAsync(FileDownloadEvent download);
    }
}
