namespace GamaEdtech.Presentation.Api.Areas.Admin.Controllers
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

    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// Admin side of the leaderboard: the top earners with what keeps each off the boards, and taking an account that isn't a
    /// learner (a content bot, a staff account) off every board. See docs/business/leaderboard.md, "Who is ranked".
    /// </summary>
    [Common.DataAnnotation.Area(nameof(Role.Admin), "Admin")]
    [Route("api/v{version:apiVersion}/[area]/[controller]")]
    [ApiVersion("1.0")]
    [Permission(Roles = [nameof(Role.Admin)])]
    public class LeaderboardController(Lazy<ILogger<LeaderboardController>> logger, Lazy<ILeaderboardService> leaderboardService)
        : ApiControllerBase<LeaderboardController>(logger)
    {
        /// <summary>The accounts with the most lifetime XP (at most 500), ranked or not.</summary>
        [HttpGet("accounts"), Produces<ApiResponse<IReadOnlyList<LeaderboardAccountDto>>>()]
        public Task<IActionResult<IReadOnlyList<LeaderboardAccountDto>>> GetAccounts([FromQuery] int? take)
            => RunAsync(() => leaderboardService.Value.GetTopAccountsAsync(take ?? 50));

        /// <summary>Takes the account off every board and out of this week's group, or puts it back.</summary>
        [HttpPut("accounts/{userId:long}/excluded"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> SetExcluded([FromRoute] long userId, [NotNull, FromBody] LeaderboardExcludeRequestViewModel request)
            => RunAsync(() => leaderboardService.Value.SetExcludedAsync(userId, request.Excluded.GetValueOrDefault()));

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
