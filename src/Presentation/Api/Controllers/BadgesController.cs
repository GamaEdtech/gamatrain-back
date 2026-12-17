namespace GamaEdtech.Presentation.Api.Controllers
{
    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Leaderboard;

    using Microsoft.AspNetCore.Mvc;

    /// <summary>The caller's badges: six families of three tiers, with progress. See docs/business/leaderboard.md, "Badges".</summary>
    [Route("api/v{version:apiVersion}/[controller]")]
    [ApiController]
    [ApiVersion("1.0")]
    [Permission(policy: null)]
    public class BadgesController(Lazy<ILogger<BadgesController>> logger, Lazy<IBadgeService> badgeService)
        : ApiControllerBase<BadgesController>(logger)
    {
        /// <summary>Every badge with the caller's progress and the next one to aim for; badges reached since the last look are earned first.</summary>
        [HttpGet("me"), Produces<ApiResponse<BadgesDto>>()]
        public Task<IActionResult<BadgesDto>> GetMine() => RunAsync(() => badgeService.Value.GetMineAsync(User.UserId()));

        /// <summary>The "new badge" moment was shown: marks the caller's new badges as seen.</summary>
        [HttpPost("seen"), Produces<ApiResponse<int>>()]
        public Task<IActionResult<int>> MarkSeen() => RunAsync(() => badgeService.Value.MarkSeenAsync(User.UserId()));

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
