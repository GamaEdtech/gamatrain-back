namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Infrastructure.Interface;

    public sealed class TeacherPastPaperService(Lazy<IPastPaperSource> pastPaperSource) : ITeacherPastPaperService
    {
        public Task<ResultData<JsonObject>> GetPapersAsync([NotNull] TeacherPaperRequestDto requestDto) =>
            pastPaperSource.Value.GetOwnPapersAsync(requestDto);

        public Task<ResultData<JsonObject>> GetPaperAsync([NotNull] TeacherPaperRequestDto requestDto) =>
            pastPaperSource.Value.GetOwnPaperAsync(requestDto);

        public Task<ResultData<JsonObject>> GetFileLinkAsync([NotNull] TeacherPaperRequestDto requestDto) =>
            pastPaperSource.Value.GetOwnPaperFileLinkAsync(requestDto);

        public Task<ResultData<JsonNode>> UploadAsync([NotNull] TeacherPaperUploadDto requestDto) =>
            pastPaperSource.Value.UploadPaperFileAsync(requestDto);

        public Task<ResultData<JsonNode>> AddAsync([NotNull] TeacherPaperRequestDto requestDto) =>
            pastPaperSource.Value.AddPaperAsync(requestDto);

        public Task<ResultData<JsonNode>> EditAsync([NotNull] TeacherPaperRequestDto requestDto) =>
            pastPaperSource.Value.EditPaperAsync(requestDto);

        public Task<ResultData<JsonNode>> DeleteAsync([NotNull] TeacherPaperRequestDto requestDto) =>
            pastPaperSource.Value.DeletePaperAsync(requestDto);
    }
}
