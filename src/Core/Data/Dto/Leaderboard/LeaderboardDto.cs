namespace GamaEdtech.Data.Dto.Leaderboard
{
    using System;
    using System.Collections.Generic;

    using GamaEdtech.Domain.Enumeration;

    public sealed class LeaderboardBoardRequestDto
    {
        /// <summary>The caller; null for a guest (only the global board then).</summary>
        public long? UserId { get; set; }

        public LeaderboardPeriod Period { get; set; }

        public LeaderboardScope Scope { get; set; }

        public LeaderboardSource Source { get; set; }
    }

    /// <summary>
    /// A person on a board, as the public sees them: their @handle and photo only when their profile is public, otherwise a
    /// stable alias ("Curious Panda 482") and an animal. Never a real name, school or id.
    /// </summary>
    public sealed class LeaderboardPersonDto
    {
        public int Rank { get; set; }

        public string Name { get; set; } = string.Empty;

        /// <summary>Profile photo URL, only for a public profile.</summary>
        public string? Photo { get; set; }

        /// <summary>The animal drawn instead of a photo (<c>panda</c>, <c>fox</c>, ...).</summary>
        public string? Animal { get; set; }

        public int Level { get; set; }

        public long Xp { get; set; }

        public bool IsMe { get; set; }

        /// <summary>Up to two of the person's best badges, by code (<c>exam-geek-2</c>).</summary>
        public IReadOnlyList<string> Badges { get; set; } = [];
    }

    /// <summary>The Everyone board: a period, a scope and a source; the top 100 and, for a signed-in caller, their own place.</summary>
    public sealed class LeaderboardBoardDto
    {
        public LeaderboardPeriod Period { get; set; }

        public LeaderboardScope Scope { get; set; }

        public LeaderboardSource Source { get; set; }

        public DateOnly WeekStart { get; set; }

        public DateTimeOffset EndsAt { get; set; }

        /// <summary>People ranked on this board (shown ones; people who hid themselves are left out).</summary>
        public int Total { get; set; }

        /// <summary>False when the caller has no school, country or grade for the scope asked: the list is then empty.</summary>
        public bool ScopeAvailable { get; set; } = true;

        public IReadOnlyList<LeaderboardPersonDto> Entries { get; set; } = [];

        public LeaderboardMyPlaceDto? Me { get; set; }
    }

    public sealed class LeaderboardMyPlaceDto
    {
        public int Rank { get; set; }

        /// <summary>"Top x%"; shown instead of the rank past the top 100.</summary>
        public int? Percentile { get; set; }

        public long Xp { get; set; }

        /// <summary>XP needed to pass the person just above; null at the top.</summary>
        public long? XpToNext { get; set; }

        /// <summary>The caller hid themselves: their place counts the shown people only.</summary>
        public bool Hidden { get; set; }

        /// <summary>The people just above and below, with the caller, when the caller is past the top 100.</summary>
        public IReadOnlyList<LeaderboardPersonDto> Neighbours { get; set; } = [];
    }

    /// <summary>The caller's weekly group: the race of up to 30 they're in this week.</summary>
    public sealed class LeaderboardGroupDto
    {
        /// <summary>False until the caller's first XP of the week seats them in a group.</summary>
        public bool Joined { get; set; }

        public string? Name { get; set; }

        public DateOnly WeekStart { get; set; }

        public DateTimeOffset EndsAt { get; set; }

        public int Members { get; set; }

        public int Capacity { get; set; }

        /// <summary>Places that earn the "Top of group" badge this week.</summary>
        public int ZoneSize { get; set; }

        public IReadOnlyList<LeaderboardPersonDto> Entries { get; set; } = [];

        public int? MyRank { get; set; }

        public long MyXp { get; set; }

        public long? XpToNext { get; set; }

        public bool InZone { get; set; }

        /// <summary>How the caller's last week ended, for the "last week" line before they join this week's group.</summary>
        public LeaderboardWeekResultDto? LastWeek { get; set; }
    }

    public sealed class LeaderboardWeekResultDto
    {
        public DateOnly WeekStart { get; set; }

        public string? GroupName { get; set; }

        public int? Rank { get; set; }

        public int Members { get; set; }

        public bool TopZone { get; set; }

        public long Xp { get; set; }
    }

    /// <summary>Schools ranked by the average XP of their members active this week (at least 3 active).</summary>
    public sealed class LeaderboardSchoolsDto
    {
        public DateOnly WeekStart { get; set; }

        public int MinActiveMembers { get; set; }

        public IReadOnlyList<LeaderboardSchoolDto> Entries { get; set; } = [];

        /// <summary>The caller's school, ranked or not.</summary>
        public LeaderboardSchoolDto? Mine { get; set; }
    }

    public sealed class LeaderboardSchoolDto
    {
        /// <summary>Null when the school isn't ranked yet (too few active members).</summary>
        public int? Rank { get; set; }

        public long Id { get; set; }

        public string? Name { get; set; }

        public string? CityName { get; set; }

        public int ActiveMembers { get; set; }

        public long AverageXp { get; set; }

        public bool IsMine { get; set; }
    }

    /// <summary>Everything the dashboard's "your place" needs: level, this week, the group, the Everyone place and your own history.</summary>
    public sealed class LeaderboardMeDto
    {
        public long Xp { get; set; }

        public int Level { get; set; }

        public string LevelTitle { get; set; } = string.Empty;

        public long LevelXp { get; set; }

        public long NextLevelXp { get; set; }

        public long WeekXp { get; set; }

        public DateTimeOffset EndsAt { get; set; }

        public LeaderboardGroupSummaryDto? Group { get; set; }

        public int? WeekRank { get; set; }

        public int? Percentile { get; set; }

        public long BestWeekXp { get; set; }

        /// <summary>The last 8 weeks, oldest first, this week last.</summary>
        public IReadOnlyList<LeaderboardHistoryDto> History { get; set; } = [];

        public bool Hidden { get; set; }

        /// <summary>Only students are ranked: false for teachers, parents, staff and excluded accounts.</summary>
        public bool Ranked { get; set; } = true;
    }

    public sealed class LeaderboardGroupSummaryDto
    {
        public string Name { get; set; } = string.Empty;

        public int Rank { get; set; }

        public int Members { get; set; }

        public int ZoneSize { get; set; }

        public bool InZone { get; set; }

        public long? XpToNext { get; set; }
    }

    public sealed class LeaderboardHistoryDto
    {
        public DateOnly WeekStart { get; set; }

        public long Xp { get; set; }
    }

    public sealed class BadgeDto
    {
        public string Code { get; set; } = string.Empty;

        /// <summary><c>school-guide</c>, <c>exam-geek</c>, <c>forum-helper</c>, <c>content-creator</c>, <c>quiz-master</c>, <c>top-scorer</c>.</summary>
        public string Family { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>1 bronze, 2 silver, 3 gold.</summary>
        public int Tier { get; set; }

        public int Goal { get; set; }

        public int Value { get; set; }

        public string Unit { get; set; } = string.Empty;

        public bool Earned { get; set; }

        public DateTimeOffset? EarnedAt { get; set; }

        /// <summary>Earned and not yet shown to the user: the site celebrates it once.</summary>
        public bool IsNew { get; set; }
    }

    public sealed class BadgesDto
    {
        public IReadOnlyList<BadgeDto> Badges { get; set; } = [];

        public int Earned { get; set; }

        /// <summary>The badge closest to being earned.</summary>
        public string? NextCode { get; set; }
    }

    /// <summary>Admin view of one account on the boards. Never on a public response.</summary>
    public sealed class LeaderboardAccountDto
    {
        public long UserId { get; set; }

        public string? UserName { get; set; }

        public long Xp { get; set; }

        /// <summary>Taken off the boards by an admin.</summary>
        public bool Excluded { get; set; }

        /// <summary>Hid themselves (still ranked, shown only to themselves).</summary>
        public bool Hidden { get; set; }

        /// <summary>An admin or a holder of a delegated permission: never ranked.</summary>
        public bool Staff { get; set; }

        public bool Enabled { get; set; }
    }
}
