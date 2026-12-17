namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Leaderboard;

    /// <summary>
    /// The leaderboard: the caller's weekly group, the Everyone board (week or all-time; global, school, country or grade;
    /// all XP or practice only), schools by average XP, the caller's own place, and the job that closes each week. See
    /// docs/business/leaderboard.md.
    /// </summary>
    [Injectable]
    public interface ILeaderboardService
    {
        Task<ResultData<LeaderboardBoardDto>> GetBoardAsync([NotNull] LeaderboardBoardRequestDto requestDto);

        Task<ResultData<LeaderboardGroupDto>> GetGroupAsync(long userId);

        Task<ResultData<LeaderboardSchoolsDto>> GetSchoolsAsync(long? userId, int? countryId);

        Task<ResultData<LeaderboardMeDto>> GetMeAsync(long userId);

        /// <summary>Hides the user from every board others see (they keep their XP and still see their own place), or shows them again.</summary>
        Task<ResultData<bool>> SetHiddenAsync(long userId, bool hidden);

        /// <summary>Admin: the accounts with the most lifetime XP, with what keeps each off the boards, to spot bots and staff.</summary>
        Task<ResultData<IReadOnlyList<LeaderboardAccountDto>>> GetTopAccountsAsync(int take);

        /// <summary>Admin: takes an account off every board and out of its weekly group (not a learner), or puts it back.</summary>
        Task<ResultData<bool>> SetExcludedAsync(long userId, bool excluded);

        /// <summary>
        /// The weekly job: for every group of a past week not closed yet, records each member's final place and the badge zone,
        /// and gives the Top Scorer badges. Runs early Monday, before the weekly report reads the results.
        /// </summary>
        Task<ResultData<int>> CloseWeeksAsync();
    }
}
