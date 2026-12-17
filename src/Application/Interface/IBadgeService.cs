namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Leaderboard;

    /// <summary>The six badge families of three tiers, earned from stored activity. See docs/business/leaderboard.md, "Badges".</summary>
    [Injectable]
    public interface IBadgeService
    {
        /// <summary>Every badge with the caller's progress; any badge reached since the last look is recorded as earned first.</summary>
        Task<ResultData<BadgesDto>> GetMineAsync(long userId);

        /// <summary>Marks the caller's new badges as shown, so the "new badge" moment plays once.</summary>
        Task<ResultData<int>> MarkSeenAsync(long userId);

        /// <summary>Records any badge the user has reached and not yet earned; returns the codes just earned.</summary>
        Task<ResultData<IReadOnlyList<string>>> EvaluateAsync(long userId);
    }
}
