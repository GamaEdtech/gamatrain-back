namespace GamaEdtech.Presentation.Api.Areas.Admin.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Practice;

    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// The practice game's scenarios: questions told as missions. Content work, so delegable: a writer or reviewer can be
    /// given it without the Admin role. See docs/business/practice-game.md, "Scenarios".
    /// </summary>
    [Common.DataAnnotation.Area(nameof(Role.Admin), "Admin")]
    [Route("api/v{version:apiVersion}/[area]/[controller]")]
    [ApiVersion("1.0")]
    [Permission(Roles = [nameof(Role.Admin)])]
    [DelegablePermission]
    public class PracticeScenariosController(Lazy<ILogger<PracticeScenariosController>> logger, Lazy<IPracticeService> practiceService)
        : ApiControllerBase<PracticeScenariosController>(logger)
    {
        /// <summary>Scenarios, newest first. <c>status</c>: Review, Confirmed or Rejected (name or value); none lists all.
        /// <c>feedback=true</c> lists the rewrite queue instead: scenarios with a reviewer's comment, highest priority first,
        /// then oldest comment first.</summary>
        [HttpGet, Produces<ApiResponse<PracticeScenarioListDto>>()]
        public Task<IActionResult<PracticeScenarioListDto>> GetList([FromQuery] string? status, [FromQuery] int? syllabusId, [FromQuery] bool feedback = false, [FromQuery] int page = 1, [FromQuery] int size = 20)
            => RunAsync(() => practiceService.Value.GetScenariosAsync(status.TryGetFromNameOrValue<Status, byte>(out var parsed) ? parsed : null, syllabusId, feedback, page, size));

        /// <summary>GAMA-board questions without a scenario that could get one (never a boss), oldest first, without their answers.
        /// <c>afterId</c> starts after that question id, so a writer that skips questions can page on.</summary>
        [HttpGet("candidates"), Produces<ApiResponse<IReadOnlyList<PracticeScenarioCandidateDto>>>()]
        public Task<IActionResult<IReadOnlyList<PracticeScenarioCandidateDto>>> GetCandidates([FromQuery] int? syllabusId, [FromQuery] long? afterId, [FromQuery] int take = 20)
            => RunAsync(() => practiceService.Value.GetScenarioCandidatesAsync(syllabusId, afterId, take));

        /// <summary>Creates or rewrites a question's scenario. Played at once unless <c>confirm</c> is false (then it waits for
        /// review). A rewrite clears the reviewer's comment.</summary>
        [HttpPut("{questionId:long}"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> Save([FromRoute] long questionId, [NotNull, FromBody] PracticeScenarioSaveViewModel request)
            => RunAsync(() => practiceService.Value.SaveScenarioAsync(new()
            {
                UserId = User.UserId(),
                QuestionId = questionId,
                Mission = request.Mission,
                Target = request.Target,
                Item = request.Item,
                Success = request.Success,
                Confirm = request.Confirm,
            }));

        /// <summary>Confirms (played from the next round) or rejects a scenario.</summary>
        [HttpPatch("{questionId:long}/review"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> Review([FromRoute] long questionId, [FromQuery] bool approve)
            => RunAsync(() => practiceService.Value.ReviewScenarioAsync(questionId, approve, User.UserId()));

        /// <summary>Leaves a rewrite comment with a priority, without taking the scenario off the game; an empty comment clears
        /// it. The scenario joins the rewrite queue (<c>feedback=true</c>).</summary>
        [HttpPatch("{questionId:long}/feedback"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> Feedback([FromRoute] long questionId, [NotNull, FromBody] PracticeScenarioFeedbackViewModel request)
            => RunAsync(() => practiceService.Value.CommentScenarioAsync(
                questionId,
                request.Comment,
                request.Priority.TryGetFromNameOrValue<PracticeScenarioPriority, byte>(out var priority) && priority is not null ? priority : PracticeScenarioPriority.Normal,
                User.UserId()));

        [HttpDelete("{questionId:long}"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> Delete([FromRoute] long questionId) => RunAsync(() => practiceService.Value.DeleteScenarioAsync(questionId));

        private async Task<IActionResult<T>> RunAsync<T>(Func<Task<ResultData<T>>> action)
        {
            try
            {
                var result = await action();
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
