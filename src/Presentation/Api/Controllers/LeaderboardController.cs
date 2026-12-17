namespace GamaEdtech.Presentation.Api.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Leaderboard;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Leaderboard;

    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// The leaderboard: one XP score from the practice game, exams and approved contributions. The caller's weekly group of
    /// 30, the Everyone board, schools by average XP, and the caller's own place. People show as their @handle (public
    /// profile) or an alias, never a real name. See docs/business/leaderboard.md.
    /// </summary>
    [Route("api/v{version:apiVersion}/[controller]")]
    [ApiController]
    [ApiVersion("1.0")]
    [Permission(policy: null)]
    public class LeaderboardController(Lazy<ILogger<LeaderboardController>> logger, Lazy<ILeaderboardService> leaderboardService)
        : ApiControllerBase<LeaderboardController>(logger)
    {
        /// <summary>
        /// The Everyone board: the top 100, and for a signed-in caller their own place (a percentile and their neighbours when
        /// below the top 100). Guests see the global board only. A guest's answer may be cached for a minute; a signed-in
        /// caller's never is, since it marks their own row.
        /// </summary>
        [AllowAnonymous]
        [HttpGet, Produces<ApiResponse<LeaderboardBoardDto>>()]
        public Task<IActionResult<LeaderboardBoardDto>> GetBoard([NotNull, FromQuery] LeaderboardRequestViewModel request)
        {
            long? userId = User.Identity?.IsAuthenticated is true ? User.UserId() : null;
            Response.Headers.CacheControl = userId is null ? "public, max-age=60" : "private, no-store";
            return RunAsync(() => leaderboardService.Value.GetBoardAsync(new()
            {
                UserId = userId,
                Period = request.Period ?? LeaderboardPeriod.Week,
                Scope = userId is null ? LeaderboardScope.Global : request.Scope ?? LeaderboardScope.Global,
                Source = request.Source ?? LeaderboardSource.All,
            }));
        }

        /// <summary>The caller's weekly group: its members, the badge zone, the caller's place, and last week's result.</summary>
        [HttpGet("group"), Produces<ApiResponse<LeaderboardGroupDto>>()]
        public Task<IActionResult<LeaderboardGroupDto>> GetGroup() => RunAsync(() => leaderboardService.Value.GetGroupAsync(User.UserId()));

        /// <summary>Schools ranked by this week's average XP per active member (at least 3 active), in the caller's country.</summary>
        [AllowAnonymous]
        [HttpGet("schools"), Produces<ApiResponse<LeaderboardSchoolsDto>>()]
        public Task<IActionResult<LeaderboardSchoolsDto>> GetSchools([FromQuery] int? countryId)
        {
            long? userId = User.Identity?.IsAuthenticated is true ? User.UserId() : null;
            Response.Headers.CacheControl = userId is null ? "public, max-age=60" : "private, no-store";
            return RunAsync(() => leaderboardService.Value.GetSchoolsAsync(userId, countryId));
        }

        /// <summary>The caller's XP, level, this week, the last 8 weeks, their best week, their group and whether they're hidden.</summary>
        [HttpGet("me"), Produces<ApiResponse<LeaderboardMeDto>>()]
        public Task<IActionResult<LeaderboardMeDto>> GetMe() => RunAsync(() => leaderboardService.Value.GetMeAsync(User.UserId()));

        /// <summary>Hides the caller from the boards others see, or shows them again.</summary>
        [HttpPut("settings"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> UpdateSettings([NotNull, FromBody] LeaderboardSettingsRequestViewModel request)
            => RunAsync(() => leaderboardService.Value.SetHiddenAsync(User.UserId(), request.Hidden.GetValueOrDefault()));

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
