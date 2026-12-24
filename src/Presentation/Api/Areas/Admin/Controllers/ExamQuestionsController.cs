namespace GamaEdtech.Presentation.Api.Areas.Admin.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.ExamAdmin;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.ExamAdmin;

    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// The admin panel's question bank, on this backend's copy: the list, one question for the edit form, adding, editing, status
    /// and deleting one no exam uses. See docs/business/exams-migration.md, "Admin".
    /// </summary>
    [Common.DataAnnotation.Area(nameof(Admin), "Admin")]
    [Route("api/v{version:apiVersion}/[area]/[controller]")]
    [ApiVersion("1.0")]
    [Permission(Roles = [nameof(Role.Admin)])]
    [DelegablePermission]
    public class ExamQuestionsController(Lazy<ILogger<ExamQuestionsController>> logger, Lazy<IExamAdminService> examAdminService)
        : ApiControllerBase<ExamQuestionsController>(logger)
    {
        // 5 MB of image plus room for the form around it.
        private const long MaxImageRequestBytes = IEditorImageService.MaxBytes + (512 * 1024);

        /// <summary>Questions, latest change first: <c>status</c>, <c>boardId</c>, <c>subjectId</c>, <c>topicId</c>, <c>type</c>, <c>level</c>,
        /// <c>ownerUserId</c>, <c>text</c> (the question, code, or the id), <c>page</c>, <c>pageSize</c> (max 100).</summary>
        [HttpGet(""), Produces<ApiResponse<ExamQuestionAdminListDto>>()]
        public Task<IActionResult<ExamQuestionAdminListDto>> GetQuestions([FromQuery] byte? status, [FromQuery] int? boardId, [FromQuery] int? subjectId,
            [FromQuery] int? topicId, [FromQuery] byte? type, [FromQuery] byte? level, [FromQuery] long? ownerUserId, [FromQuery] string? text,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
            AnswerAsync(() => examAdminService.Value.GetQuestionsAsync(new()
            {
                Status = status,
                BoardId = boardId,
                SubjectId = subjectId,
                TopicId = topicId,
                Type = type,
                Level = level,
                OwnerUserId = ownerUserId,
                Text = text,
                Page = page,
                PageSize = pageSize,
            }));

        [HttpGet("{id:long}"), Produces<ApiResponse<ExamQuestionAdminDto>>()]
        public Task<IActionResult<ExamQuestionAdminDto>> GetQuestion([FromRoute] long id) => AnswerAsync(() => examAdminService.Value.GetQuestionAsync(id));

        /// <summary>Adds a question owned by the caller (waiting unless a status is sent); answers its id.</summary>
        [HttpPost(""), Produces<ApiResponse<long>>()]
        public Task<IActionResult<long>> CreateQuestion([NotNull, FromBody] ExamQuestionRequestViewModel request) =>
            AnswerAsync(() => examAdminService.Value.CreateQuestionAsync(User.UserId(), ToDto(request)));

        [HttpPut("{id:long}"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> UpdateQuestion([FromRoute] long id, [NotNull, FromBody] ExamQuestionRequestViewModel request) =>
            AnswerAsync(() => examAdminService.Value.UpdateQuestionAsync(id, ToDto(request)));

        [HttpPut("{id:long}/status"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> SetQuestionStatus([FromRoute] long id, [NotNull, FromBody] ExamStatusRequestViewModel request) =>
            AnswerAsync(() => examAdminService.Value.SetQuestionStatusAsync(id, request.Status.GetValueOrDefault()));

        /// <summary>Sets one of the question's separate images, gama-api's way: <c>slot</c> is <c>question</c>, <c>a</c>-<c>d</c> or
        /// <c>answerFull</c>; the form field <c>file</c> is a JPG, PNG, GIF or WebP of at most 5 MB. Answers the image's link.</summary>
        [HttpPut("{id:long}/images/{slot}"), Produces<ApiResponse<string>>()]
        [RequestSizeLimit(MaxImageRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxImageRequestBytes)]
        public Task<IActionResult<string>> SetQuestionImage([FromRoute] long id, [FromRoute] string slot, [NotNull] IFormFile file) =>
            AnswerAsync(async () =>
            {
                using MemoryStream content = new();
                await file.CopyToAsync(content);
                return await examAdminService.Value.SetQuestionImageAsync(id, slot, content.ToArray());
            });

        /// <summary>Takes one of the question's separate images off it (same <c>slot</c> names).</summary>
        [HttpDelete("{id:long}/images/{slot}"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> RemoveQuestionImage([FromRoute] long id, [FromRoute] string slot) =>
            AnswerAsync(() => examAdminService.Value.RemoveQuestionImageAsync(id, slot));

        /// <summary>Deletes a question no exam uses.</summary>
        [HttpDelete("{id:long}"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> DeleteQuestion([FromRoute] long id) => AnswerAsync(() => examAdminService.Value.DeleteQuestionAsync(id));

        private static ExamQuestionEditDto ToDto(ExamQuestionRequestViewModel request) => new()
        {
            BoardId = request.BoardId,
            GradeId = request.GradeId,
            SubjectId = request.SubjectId,
            CoreTopicIds = request.CoreTopicIds,
            Level = request.Level,
            Type = request.Type,
            Question = request.Question,
            AnswerA = request.AnswerA,
            AnswerB = request.AnswerB,
            AnswerC = request.AnswerC,
            AnswerD = request.AnswerD,
            AnswerFull = request.AnswerFull,
            TrueAnswer = request.TrueAnswer,
            Resource = request.Resource,
            Status = request.Status,
            ImageSlots = request.ImageSlots,
            Marks = request.Marks,
            MarkPoints = request.MarkPoints?.Select(t => new Data.Dto.ExamImport.ExamMarkPointDto { Text = t.Text ?? string.Empty, Marks = t.Marks }).ToList(),
            NotMarkedOnline = request.NotMarkedOnline,
        };

        private async Task<IActionResult<T>> AnswerAsync<T>(Func<Task<ResultData<T>>> call)
        {
            try
            {
                var result = await call();
                return Ok<T>(new(result.Errors) { Data = result.Data });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<T>(new(new Error { Message = exc.Message }));
            }
        }
    }
}
