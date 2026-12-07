namespace GamaEdtech.Presentation.Api.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Presentation.ViewModel.Practice;

    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// The practice game (Alpha Challenge): rounds of questions from the question bank, answers checked here, XP, levels,
    /// the daily goal and streak, badges, themes, the weekly leaderboard and the reminder email setting. Always the caller's
    /// own. See docs/business/practice-game.md.
    /// </summary>
    [Route("api/v{version:apiVersion}/[controller]")]
    [ApiController]
    [ApiVersion("1.0")]
    [Permission(policy: null)]
    public class PracticeController(Lazy<ILogger<PracticeController>> logger, Lazy<IPracticeService> practiceService)
        : ApiControllerBase<PracticeController>(logger)
    {
        /// <summary>The caller's XP, level, streak, today's goal, last 7 days, badges and settings.</summary>
        [HttpGet("me"), Produces<ApiResponse<PracticeProfileDto>>()]
        public Task<IActionResult<PracticeProfileDto>> GetProfile() => RunAsync(() => practiceService.Value.GetProfileAsync(User.UserId()));

        /// <summary>What can be played: boards; with <c>boardId</c> its grades; with both its subjects. Each with its question count.</summary>
        [HttpGet("catalog"), Produces<ApiResponse<IReadOnlyList<PracticeCatalogItemDto>>>()]
        public Task<IActionResult<IReadOnlyList<PracticeCatalogItemDto>>> GetCatalog([FromQuery] int? boardId, [FromQuery] int? qualificationId)
            => RunAsync(() => practiceService.Value.GetCatalogAsync(boardId, qualificationId));

        /// <summary>Starts a round: its questions without their answers.</summary>
        [HttpPost("rounds"), Produces<ApiResponse<PracticeRoundDto>>()]
        public Task<IActionResult<PracticeRoundDto>> StartRound([NotNull, FromBody] PracticeRoundRequestViewModel request) => RunAsync(() => practiceService.Value.StartRoundAsync(new()
        {
            UserId = User.UserId(),
            BoardId = request.BoardId,
            QualificationId = request.QualificationId,
            SyllabusId = request.SyllabusId,
            TimeZone = request.TimeZone,
        }));

        /// <summary>Answers one question of the round: right or wrong, the right option, the explanation and the XP.</summary>
        [HttpPost("rounds/{id:long}/answers"), Produces<ApiResponse<PracticeAnswerResultDto>>()]
        public Task<IActionResult<PracticeAnswerResultDto>> Answer([FromRoute] long id, [NotNull, FromBody] PracticeAnswerRequestViewModel request)
            => RunAsync(() => practiceService.Value.AnswerAsync(new()
            {
                UserId = User.UserId(),
                RoundId = id,
                QuestionId = request.QuestionId.GetValueOrDefault(),
                Choice = request.Choice.GetValueOrDefault(),
                Seconds = request.Seconds.GetValueOrDefault(),
            }));

        /// <summary>Ends the round: the summary, the perfect-round bonus and new badges.</summary>
        [HttpPost("rounds/{id:long}/finish"), Produces<ApiResponse<PracticeRoundSummaryDto>>()]
        public Task<IActionResult<PracticeRoundSummaryDto>> FinishRound([FromRoute] long id) => RunAsync(() => practiceService.Value.FinishRoundAsync(User.UserId(), id));

        [HttpGet("themes"), Produces<ApiResponse<IReadOnlyList<PracticeThemeDto>>>()]
        public Task<IActionResult<IReadOnlyList<PracticeThemeDto>>> GetThemes() => RunAsync(() => practiceService.Value.GetThemesAsync(User.UserId()));

        /// <summary>Buys a premium theme once: plan quota first, then points. Already owned costs nothing.</summary>
        [HttpPost("themes/{code}/purchase"), Produces<ApiResponse<PracticeThemeDto>>()]
        public Task<IActionResult<PracticeThemeDto>> PurchaseTheme([NotNull, FromRoute] string code) => RunAsync(() => practiceService.Value.PurchaseThemeAsync(User.UserId(), code));

        [HttpPut("themes/{code}/equip"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> EquipTheme([NotNull, FromRoute] string code) => RunAsync(() => practiceService.Value.EquipThemeAsync(User.UserId(), code));

        /// <summary>The reminder email, the daily goal (5, 10 or 15 minutes) and the time zone; returns the profile.</summary>
        [HttpPut("settings"), Produces<ApiResponse<PracticeProfileDto>>()]
        public Task<IActionResult<PracticeProfileDto>> UpdateSettings([NotNull, FromBody] PracticeSettingsRequestViewModel request)
            => RunAsync(() => practiceService.Value.UpdateSettingsAsync(new()
            {
                UserId = User.UserId(),
                Reminders = request.Reminders,
                GoalMinutes = request.GoalMinutes,
                TimeZone = request.TimeZone,
            }));

        /// <summary>This week's top 20 by XP and the caller's rank.</summary>
        [HttpGet("leaderboard"), Produces<ApiResponse<PracticeLeaderboardDto>>()]
        public Task<IActionResult<PracticeLeaderboardDto>> GetLeaderboard() => RunAsync(() => practiceService.Value.GetLeaderboardAsync(User.UserId()));

        /// <summary>The link in every reminder email. Anonymous by design: the token is the credential and never expires.</summary>
        [AllowAnonymous]
        [HttpGet("unsubscribe"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> Unsubscribe([FromQuery] long userId, [NotNull, FromQuery] string token)
            => RunAsync(() => practiceService.Value.UnsubscribeAsync(userId, token));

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
