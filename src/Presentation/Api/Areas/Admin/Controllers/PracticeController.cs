namespace GamaEdtech.Presentation.Api.Areas.Admin.Controllers
{
    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// Admin side of the practice game: its numbers, and the reminder email's pause switch and preview. Not delegable. See
    /// docs/business/practice-game.md, "Admin statistics".
    /// </summary>
    [Common.DataAnnotation.Area(nameof(Role.Admin), "Admin")]
    [Route("api/v{version:apiVersion}/[area]/[controller]")]
    [ApiVersion("1.0")]
    [Permission(Roles = [nameof(Role.Admin)])]
    public class PracticeController(Lazy<ILogger<PracticeController>> logger, Lazy<IPracticeService> practiceService)
        : ApiControllerBase<PracticeController>(logger)
    {
        /// <summary>Players, activity, retention, streaks, reminders, themes, subjects and the hardest questions for the last
        /// <c>days</c> days (7 to 90, default 30).</summary>
        [HttpGet("stats"), Produces<ApiResponse<PracticeStatsDto>>()]
        public Task<IActionResult<PracticeStatsDto>> GetStats([FromQuery] int days = 30) => RunAsync(() => practiceService.Value.GetStatsAsync(days));

        /// <summary>Whether this server may send reminders, and whether an admin paused them.</summary>
        [HttpGet("reminders/status"), Produces<ApiResponse<PracticeReminderStatusDto>>()]
        public Task<IActionResult<PracticeReminderStatusDto>> GetReminderStatus() => RunAsync(practiceService.Value.GetReminderStatusAsync);

        /// <summary>Pauses or resumes the reminder email for everyone, from the next hourly run. No deploy.</summary>
        [HttpPut("reminders/status"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> SetRemindersPaused([FromQuery] bool paused) => RunAsync(() => practiceService.Value.SetRemindersPausedAsync(paused));

        /// <summary>The reminder a player would get today, exactly as the job would build it. Sends nothing.</summary>
        [HttpGet("reminders/preview"), Produces<ApiResponse<PracticeReminderEmailDto>>()]
        public Task<IActionResult<PracticeReminderEmailDto>> PreviewReminder([FromQuery] long userId) => RunAsync(() => practiceService.Value.PreviewReminderAsync(userId));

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
