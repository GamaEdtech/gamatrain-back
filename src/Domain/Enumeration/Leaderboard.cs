namespace GamaEdtech.Domain.Enumeration
{
    /// <summary>The period a leaderboard ranks: this week (Monday 00:00 UTC) or all-time.</summary>
    public enum LeaderboardPeriod
    {
        Week = 0,
        All = 1,
    }

    /// <summary>Who a board ranks against: everyone, the caller's school, country or grade/board.</summary>
    public enum LeaderboardScope
    {
        Global = 0,
        School = 1,
        Country = 2,
        Grade = 3,
    }

    /// <summary>Which XP a board counts: all of it, or the practice game's only.</summary>
    public enum LeaderboardSource
    {
        All = 0,
        Practice = 1,
    }
}
