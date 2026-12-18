namespace GamaEdtech.Application.Service
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;
    using System.Linq.Expressions;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Leaderboard;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// The leaderboard's reads and its weekly close. Everyone is shown by @handle and photo only when their profile is public,
    /// otherwise by a stable alias and an animal; staff and service accounts are never ranked. See docs/business/leaderboard.md.
    /// </summary>
    public class LeaderboardService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<LeaderboardService>> localizer, Lazy<ILogger<LeaderboardService>> logger
        , Lazy<IFileService> fileService, Lazy<IBadgeService> badgeService)
        : LocalizableServiceBase<LeaderboardService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), ILeaderboardService
    {
        /// <summary>
        /// Who is ranked: students only. That is enabled users with no role but Student (so no teacher, parent, advisor, finance
        /// or admin) who hold no delegated admin permission and weren't taken off the boards by an admin (content bots). An
        /// account without any role is ranked: most learners never pick one.
        /// </summary>
        public static readonly Expression<Func<ApplicationUser, bool>> Ranked = t => t.Enabled
            && !t.ExcludedFromLeaderboards
            && !t.UserRoles!.Any(r => r.Role!.Name != nameof(Role.Student))
            && !t.UserClaims!.Any(c => c.ClaimType == PermissionConstants.PermissionPolicy);

        public async Task<ResultData<LeaderboardBoardDto>> GetBoardAsync([NotNull] LeaderboardBoardRequestDto requestDto)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var week = XpRules.WeekStart(now);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var dto = new LeaderboardBoardDto
                {
                    Period = requestDto.Period,
                    Scope = requestDto.Scope,
                    Source = requestDto.Source,
                    WeekStart = week,
                    EndsAt = XpRules.WeekEnd(week),
                };

                var people = await ScopeAsync(uow, requestDto.Scope, requestDto.UserId);
                if (people is null)
                {
                    dto.ScopeAvailable = false;
                    return new(OperationResult.Succeeded) { Data = dto };
                }

                var scored = Scored(uow, people, requestDto.Period, requestDto.Source, week);
                var shown = scored.Where(t => !t.Hidden);
                dto.Total = await shown.CountAsync();

                // Someone hidden is left out for everyone else, but still sees their own row where it would be.
                var caller = requestDto.UserId ?? 0;
                var top = await Order(scored.Where(t => !t.Hidden || t.UserId == caller)).Take(XpRules.TopListSize).ToListAsync();
                dto.Entries = await PeopleAsync(uow, top, 1, requestDto.UserId);

                if (requestDto.UserId is long userId)
                {
                    dto.Me = await PlaceAsync(uow, scored, userId, dto.Total);
                }

                return new(OperationResult.Succeeded) { Data = dto };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<LeaderboardGroupDto>> GetGroupAsync(long userId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                return new(OperationResult.Succeeded) { Data = await GroupAsync(uow, userId, XpRules.WeekStart(DateTimeOffset.UtcNow)) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<LeaderboardSchoolsDto>> GetSchoolsAsync(long? userId, int? countryId)
        {
            try
            {
                var week = XpRules.WeekStart(DateTimeOffset.UtcNow);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var weekRows = uow.GetRepository<LeaderboardWeek>().GetManyQueryable(t => t.WeekStart == week && t.Xp > 0);
                var people = uow.GetRepository<ApplicationUser>().GetManyQueryable(Ranked).Where(t => !t.HideFromLeaderboards);
                var active = await weekRows.Join(people, w => w.UserId, p => p.Id, (w, p) => new { p.Id, w.Xp, p.SchoolId }).ToListAsync();
                var ids = active.Select(t => t.Id).ToList();
                var memberships = await uow.GetRepository<SchoolMember>().GetManyQueryable(t => ids.Contains(t.UserId))
                    .Select(t => new { t.UserId, t.SchoolId }).ToListAsync();
                var xpOf = active.ToDictionary(t => t.Id, t => (long)t.Xp);

                // A member is the profile school and any school joined; each person counts once per school.
                var pairs = active.Where(t => t.SchoolId is not null).Select(t => (UserId: t.Id, SchoolId: t.SchoolId!.Value))
                    .Concat(memberships.Select(t => (t.UserId, t.SchoolId))).Distinct().ToList();
                var bySchool = pairs.GroupBy(t => t.SchoolId).Select(t => new
                {
                    SchoolId = t.Key,
                    Members = t.Count(),
                    Average = (long)Math.Round(t.Average(m => xpOf[m.UserId])),
                }).ToList();

                var mySchool = userId is long caller ? await SchoolOfAsync(uow, caller) : null;
                var schoolIds = bySchool.Select(t => t.SchoolId).Append(mySchool ?? 0).Distinct().ToList();
                var schools = await uow.GetRepository<School>().GetManyQueryable(t => schoolIds.Contains(t.Id) && !t.IsDeleted)
                    .Select(t => new { t.Id, t.Name, t.CountryId, CityName = t.City != null ? t.City.Title : null }).ToDictionaryAsync(t => t.Id);

                var ranked = bySchool.Where(t => t.Members >= XpRules.MinActiveSchoolMembers && schools.TryGetValue(t.SchoolId, out var school)
                        && (countryId is null || school.CountryId == countryId))
                    .OrderByDescending(t => t.Average).ThenByDescending(t => t.Members).ThenBy(t => t.SchoolId)
                    .Select((t, i) => new LeaderboardSchoolDto
                    {
                        Rank = i + 1,
                        Id = t.SchoolId,
                        Name = schools[t.SchoolId].Name,
                        CityName = schools[t.SchoolId].CityName,
                        ActiveMembers = t.Members,
                        AverageXp = t.Average,
                        IsMine = t.SchoolId == mySchool,
                    }).ToList();

                LeaderboardSchoolDto? mine = null;
                if (mySchool is long my && schools.TryGetValue(my, out var info))
                {
                    var stats = bySchool.Find(t => t.SchoolId == my);
                    mine = ranked.Find(t => t.Id == my) ?? new()
                    {
                        Id = my,
                        Name = info.Name,
                        CityName = info.CityName,
                        ActiveMembers = stats?.Members ?? 0,
                        AverageXp = stats?.Average ?? 0,
                        IsMine = true,
                    };
                }

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        WeekStart = week,
                        MinActiveMembers = XpRules.MinActiveSchoolMembers,
                        Entries = [.. ranked.Take(XpRules.TopListSize)],
                        Mine = mine,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<LeaderboardMeDto>> GetMeAsync(long userId)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var week = XpRules.WeekStart(now);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var users = uow.GetRepository<ApplicationUser>();
                var user = await users.GetManyQueryable(t => t.Id == userId).Select(t => new { t.Xp, t.HideFromLeaderboards }).FirstOrDefaultAsync();
                if (user is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = "User not found." },] };
                }

                var weeks = uow.GetRepository<LeaderboardWeek>();
                var from = week.AddDays(-7 * (XpRules.HistoryWeeks - 1));
                var history = await weeks.GetManyQueryable(t => t.UserId == userId && t.WeekStart >= from)
                    .Select(t => new { t.WeekStart, t.Xp }).ToDictionaryAsync(t => t.WeekStart, t => (long)t.Xp);
                var best = await weeks.GetManyQueryable(t => t.UserId == userId).MaxAsync(t => (int?)t.Xp) ?? 0;
                var level = XpRules.LevelOf(user.Xp);
                var dto = new LeaderboardMeDto
                {
                    Xp = user.Xp,
                    Level = level,
                    LevelTitle = XpRules.LevelTitle(level),
                    LevelXp = XpRules.LevelStart(level),
                    NextLevelXp = XpRules.LevelStart(level + 1),
                    WeekXp = history.GetValueOrDefault(week),
                    EndsAt = XpRules.WeekEnd(week),
                    BestWeekXp = best,
                    History = [.. Enumerable.Range(0, XpRules.HistoryWeeks).Select(i => from.AddDays(7 * i))
                        .Select(t => new LeaderboardHistoryDto { WeekStart = t, Xp = history.GetValueOrDefault(t) })],
                    Hidden = user.HideFromLeaderboards,
                    Ranked = await users.GetManyQueryable(Ranked).AnyAsync(t => t.Id == userId),
                };

                if (dto.Ranked)
                {
                    var group = await GroupAsync(uow, userId, week);
                    if (group.Joined && group.MyRank is int rank)
                    {
                        dto.Group = new()
                        {
                            Name = group.Name ?? string.Empty,
                            Rank = rank,
                            Members = group.Members,
                            ZoneSize = group.ZoneSize,
                            InZone = group.InZone,
                            XpToNext = group.XpToNext,
                        };
                    }

                    if (dto.WeekXp > 0)
                    {
                        var people = users.GetManyQueryable(Ranked);
                        var scored = Scored(uow, people, LeaderboardPeriod.Week, LeaderboardSource.All, week);
                        var total = await scored.CountAsync(t => !t.Hidden);
                        var place = await PlaceAsync(uow, scored, userId, total, neighbours: false);
                        dto.WeekRank = place?.Rank;
                        dto.Percentile = place?.Percentile;
                    }
                }

                return new(OperationResult.Succeeded) { Data = dto };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> SetHiddenAsync(long userId, bool hidden)
        {
            try
            {
                var changed = await UnitOfWorkProvider.Value.CreateUnitOfWork().GetRepository<ApplicationUser>()
                    .GetManyQueryable(t => t.Id == userId).ExecuteUpdateAsync(t => t.SetProperty(p => p.HideFromLeaderboards, hidden));
                return new(OperationResult.Succeeded) { Data = changed > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<IReadOnlyList<LeaderboardAccountDto>>> GetTopAccountsAsync(int take)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var adminRole = nameof(Role.Admin);
                var accounts = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Xp > 0)
                    .OrderByDescending(t => t.Xp).ThenBy(t => t.Id).Take(Math.Clamp(take, 1, 500))
                    .Select(t => new LeaderboardAccountDto
                    {
                        UserId = t.Id,
                        UserName = t.UserName,
                        Xp = t.Xp,
                        Excluded = t.ExcludedFromLeaderboards,
                        Hidden = t.HideFromLeaderboards,
                        Staff = t.UserRoles!.Any(r => r.Role!.Name == adminRole) || t.UserClaims!.Any(c => c.ClaimType == PermissionConstants.PermissionPolicy),
                        Enabled = t.Enabled,
                    }).ToListAsync();
                return new(OperationResult.Succeeded) { Data = accounts };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> SetExcludedAsync(long userId, bool excluded)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var changed = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == userId)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.ExcludedFromLeaderboards, excluded));
                if (changed == 0)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = "User not found." },] };
                }

                if (excluded)
                {
                    // Gives back the seat in this week's group, so a real learner can take it.
                    var week = XpRules.WeekStart(DateTimeOffset.UtcNow);
                    var groupId = await uow.GetRepository<LeaderboardWeek>().GetManyQueryable(t => t.UserId == userId && t.WeekStart == week)
                        .Select(t => t.GroupId).FirstOrDefaultAsync();
                    if (groupId is long group && await uow.GetRepository<LeaderboardWeek>().GetManyQueryable(t => t.UserId == userId && t.WeekStart == week && t.GroupId == group)
                        .ExecuteUpdateAsync(t => t.SetProperty(p => p.GroupId, (long?)null)) > 0)
                    {
                        _ = await uow.GetRepository<LeaderboardGroup>().GetManyQueryable(t => t.Id == group && t.Members > 0)
                            .ExecuteUpdateAsync(t => t.SetProperty(p => p.Members, p => p.Members - 1));
                    }
                }

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<int>> CloseWeeksAsync()
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var current = XpRules.WeekStart(now);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var groups = await uow.GetRepository<LeaderboardGroup>()
                    .GetManyQueryable(t => t.WeekStart < current && t.ClosedAt == null, tracking: true).ToListAsync();
                HashSet<long> finishers = [];
                foreach (var group in groups)
                {
                    // Only people still ranked get a place; anyone taken off the boards during the week keeps no rank.
                    var ranked = uow.GetRepository<ApplicationUser>().GetManyQueryable(Ranked).Select(t => t.Id);
                    var rows = await uow.GetRepository<LeaderboardWeek>().GetManyQueryable(t => t.GroupId == group.Id && ranked.Contains(t.UserId), tracking: true)
                        .OrderByDescending(t => t.Xp).ThenBy(t => t.LastXpAt).ThenBy(t => t.UserId).ToListAsync();
                    var zone = XpRules.ZoneSize(rows.Count(t => t.Xp > 0));
                    for (var i = 0; i < rows.Count; i++)
                    {
                        rows[i].FinalRank = i + 1;
                        rows[i].TopZone = i < zone && rows[i].Xp > 0;
                        if (rows[i].TopZone)
                        {
                            _ = finishers.Add(rows[i].UserId);
                        }
                    }

                    group.ClosedAt = now;
                    _ = await uow.SaveChangesAsync();
                }

                foreach (var userId in finishers)
                {
                    _ = await badgeService.Value.EvaluateAsync(userId);
                }

                return new(OperationResult.Succeeded) { Data = groups.Count };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        private static IQueryable<ScoreRow> Order(IQueryable<ScoreRow> rows) => rows.OrderByDescending(t => t.Score).ThenBy(t => t.LastXpAt).ThenBy(t => t.UserId);

        /// <summary>
        /// Everyone of <paramref name="people"/> with a score for the period: this week's XP (or its practice part) from the week
        /// rows, or the lifetime total (all-time practice: the sum of the weekly practice parts).
        /// </summary>
        private static IQueryable<ScoreRow> Scored(IUnitOfWork uow, IQueryable<ApplicationUser> people, LeaderboardPeriod period, LeaderboardSource source, DateOnly week)
        {
            var weeks = uow.GetRepository<LeaderboardWeek>().GetManyQueryable();
            var practice = source == LeaderboardSource.Practice;
            if (period == LeaderboardPeriod.Week)
            {
                var thisWeek = practice ? weeks.Where(t => t.WeekStart == week && t.PracticeXp > 0) : weeks.Where(t => t.WeekStart == week && t.Xp > 0);
                return thisWeek.Join(people, w => w.UserId, p => p.Id, (w, p) => new ScoreRow
                {
                    UserId = w.UserId,
                    Score = practice ? w.PracticeXp : w.Xp,
                    LastXpAt = w.LastXpAt,
                    Hidden = p.HideFromLeaderboards,
                });
            }

            var never = DateTimeOffset.MinValue;
            return practice
                ? people.Where(p => weeks.Any(w => w.UserId == p.Id && w.PracticeXp > 0)).Select(p => new ScoreRow
                {
                    UserId = p.Id,
                    Score = weeks.Where(w => w.UserId == p.Id).Sum(w => (long)w.PracticeXp),
                    LastXpAt = never,
                    Hidden = p.HideFromLeaderboards,
                })
                : people.Where(p => p.Xp > 0).Select(p => new ScoreRow
                {
                    UserId = p.Id,
                    Score = p.Xp,
                    LastXpAt = never,
                    Hidden = p.HideFromLeaderboards,
                });
        }

        /// <summary>
        /// The people of a scope, or null when the caller has nothing to scope by (no school, country or grade, or a guest
        /// asking for one).
        /// </summary>
        private static async Task<IQueryable<ApplicationUser>?> ScopeAsync(IUnitOfWork uow, LeaderboardScope scope, long? userId)
        {
            var people = uow.GetRepository<ApplicationUser>().GetManyQueryable(Ranked);
            if (scope == LeaderboardScope.Global)
            {
                return people;
            }

            if (userId is not long caller)
            {
                return null;
            }

            switch (scope)
            {
                case LeaderboardScope.School:
                    var schoolId = await SchoolOfAsync(uow, caller);
                    if (schoolId is not long school)
                    {
                        return null;
                    }

                    var members = uow.GetRepository<SchoolMember>().GetManyQueryable(t => t.SchoolId == school).Select(t => t.UserId);
                    return people.Where(t => t.SchoolId == school || members.Contains(t.Id));

                case LeaderboardScope.Country:
                    var countryId = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == caller)
                        .Select(t => t.City != null && t.City.Parent != null ? t.City.Parent.ParentId : null).FirstOrDefaultAsync();
                    return countryId is int country ? people.Where(t => t.City != null && t.City.Parent != null && t.City.Parent.ParentId == country) : null;

                default:
                    var mine = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == caller)
                        .Select(t => new { t.Board, t.Grade }).FirstOrDefaultAsync();
                    if (mine?.Board is not int board)
                    {
                        return null;
                    }

                    return mine.Grade is int grade ? people.Where(t => t.Board == board && t.Grade == grade) : people.Where(t => t.Board == board);
            }
        }

        /// <summary>The profile school, else the school most recently joined.</summary>
        private static async Task<long?> SchoolOfAsync(IUnitOfWork uow, long userId) =>
            await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == userId).Select(t => t.SchoolId).FirstOrDefaultAsync()
            ?? await uow.GetRepository<SchoolMember>().GetManyQueryable(t => t.UserId == userId)
                .OrderByDescending(t => t.CreationDate).Select(t => (long?)t.SchoolId).FirstOrDefaultAsync();

        /// <summary>
        /// The caller's place among the shown people of a board: rank, percentile, the XP to pass the next person and, past the
        /// top 100, the people around them. A hidden caller is placed among the shown people without taking anyone's place.
        /// </summary>
        private async Task<LeaderboardMyPlaceDto?> PlaceAsync(IUnitOfWork uow, IQueryable<ScoreRow> scored, long userId, int shownTotal, bool neighbours = true)
        {
            var me = await scored.Where(t => t.UserId == userId).FirstOrDefaultAsync();
            if (me is null)
            {
                return null;
            }

            var shown = scored.Where(t => !t.Hidden);
            var score = me.Score;
            var last = me.LastXpAt;
            var id = me.UserId;
            var ahead = shown.Where(t => t.Score > score || (t.Score == score && (t.LastXpAt < last || (t.LastXpAt == last && t.UserId < id))));
            var rank = await ahead.CountAsync() + 1;
            var next = await ahead.OrderBy(t => t.Score).ThenByDescending(t => t.LastXpAt).ThenByDescending(t => t.UserId).Select(t => (long?)t.Score).FirstOrDefaultAsync();
            var place = new LeaderboardMyPlaceDto
            {
                Rank = rank,
                Percentile = XpRules.Percentile(rank, shownTotal + (me.Hidden ? 1 : 0)),
                Xp = score,
                XpToNext = next is long above ? above - score + 1 : null,
                Hidden = me.Hidden,
            };

            if (neighbours && rank > XpRules.TopListSize)
            {
                var before = await ahead.OrderBy(t => t.Score).ThenByDescending(t => t.LastXpAt).ThenByDescending(t => t.UserId).Take(XpRules.Neighbours).ToListAsync();
                before.Reverse();
                var after = await Order(shown.Where(t => t.UserId != id && !(t.Score > score || (t.Score == score && (t.LastXpAt < last || (t.LastXpAt == last && t.UserId < id))))))
                    .Take(XpRules.Neighbours).ToListAsync();
                place.Neighbours = await PeopleAsync(uow, [.. before, me, .. after], rank - before.Count, userId);
            }

            return place;
        }

        /// <summary>The caller's group this week with every member, or how last week ended while they haven't joined one yet.</summary>
        private async Task<LeaderboardGroupDto> GroupAsync(IUnitOfWork uow, long userId, DateOnly week)
        {
            var weeks = uow.GetRepository<LeaderboardWeek>();
            var dto = new LeaderboardGroupDto { WeekStart = week, EndsAt = XpRules.WeekEnd(week), Capacity = XpRules.GroupSize };
            var groupId = await weeks.GetManyQueryable(t => t.UserId == userId && t.WeekStart == week).Select(t => t.GroupId).FirstOrDefaultAsync();
            if (groupId is not long group)
            {
                var lastWeek = week.AddDays(-7);
                dto.LastWeek = await weeks.GetManyQueryable(t => t.UserId == userId && t.WeekStart == lastWeek)
                    .Select(t => new LeaderboardWeekResultDto
                    {
                        WeekStart = t.WeekStart,
                        GroupName = null,
                        Rank = t.FinalRank,
                        Members = t.GroupId != null ? weeks.GetManyQueryable().Count(w => w.GroupId == t.GroupId) : 0,
                        TopZone = t.TopZone,
                        Xp = t.Xp,
                    }).FirstOrDefaultAsync();
                var lastGroup = await weeks.GetManyQueryable(t => t.UserId == userId && t.WeekStart == lastWeek).Select(t => t.GroupId).FirstOrDefaultAsync();
                if (dto.LastWeek is not null && lastGroup is long last)
                {
                    dto.LastWeek.GroupName = XpRules.GroupName(last);
                }

                return dto;
            }

            // Someone who stopped being ranked during the week (taken off the boards, disabled) drops out of the group's list.
            var rows = await weeks.GetManyQueryable(t => t.GroupId == group)
                .Join(uow.GetRepository<ApplicationUser>().GetManyQueryable(Ranked), w => w.UserId, p => p.Id, (w, p) => new ScoreRow
                {
                    UserId = w.UserId,
                    Score = w.Xp,
                    LastXpAt = w.LastXpAt,
                    Hidden = p.HideFromLeaderboards,
                }).ToListAsync();
            rows = [.. rows.OrderByDescending(t => t.Score).ThenBy(t => t.LastXpAt).ThenBy(t => t.UserId)];
            var myIndex = rows.FindIndex(t => t.UserId == userId);
            dto.Joined = true;
            dto.Name = XpRules.GroupName(group);
            dto.Members = rows.Count;
            dto.ZoneSize = XpRules.ZoneSize(rows.Count(t => t.Score > 0));
            dto.Entries = await PeopleAsync(uow, rows, 1, userId, hiddenAsAnonymous: true);
            if (myIndex >= 0)
            {
                dto.MyRank = myIndex + 1;
                dto.MyXp = rows[myIndex].Score;
                dto.InZone = myIndex < dto.ZoneSize && rows[myIndex].Score > 0;
                dto.XpToNext = myIndex > 0 ? rows[myIndex - 1].Score - rows[myIndex].Score + 1 : null;
            }

            return dto;
        }

        /// <summary>
        /// Rows as the public sees them, ranked from <paramref name="firstRank"/>. In a group, people who hid themselves still
        /// hold their place but show as an anonymous learner.
        /// </summary>
        private async Task<IReadOnlyList<LeaderboardPersonDto>> PeopleAsync(IUnitOfWork uow, IReadOnlyList<ScoreRow> rows, int firstRank, long? userId, bool hiddenAsAnonymous = false)
        {
            if (rows.Count == 0)
            {
                return [];
            }

            var ids = rows.Select(t => t.UserId).ToList();
            var users = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => ids.Contains(t.Id))
                .Select(t => new { t.Id, t.Handle, t.AvatarId, t.ProfileVisibility, t.Xp }).ToDictionaryAsync(t => t.Id);
            var badges = (await uow.GetRepository<UserBadge>().GetManyQueryable(t => ids.Contains(t.UserId))
                    .Select(t => new { t.UserId, t.Code, t.EarnedAt }).ToListAsync())
                .GroupBy(t => t.UserId)
                .ToDictionary(t => t.Key, t => (IReadOnlyList<string>)[.. t
                    .OrderByDescending(b => BadgeRules.Find(b.Code)?.Tier ?? 0).ThenByDescending(b => b.EarnedAt)
                    .Select(b => b.Code).Take(2)]);

            return [.. rows.Select((row, i) =>
            {
                var user = users.GetValueOrDefault(row.UserId);
                var isMe = row.UserId == userId;
                var person = new LeaderboardPersonDto
                {
                    Rank = firstRank + i,
                    Xp = row.Score,
                    IsMe = isMe,
                    Level = XpRules.LevelOf(user?.Xp ?? 0),
                };

                if (row.Hidden && hiddenAsAnonymous && !isMe)
                {
                    person.Name = XpRules.HiddenName;
                    return person;
                }

                var isPublic = user?.ProfileVisibility == ProfileVisibility.Public;
                person.Name = isPublic && !string.IsNullOrWhiteSpace(user!.Handle) ? $"@{user.Handle}" : XpRules.Alias(row.UserId);
                person.Photo = isPublic && !string.IsNullOrWhiteSpace(user!.AvatarId)
                    ? fileService.Value.GetStaticFileUrl(new() { FileId = user.AvatarId, ContainerType = ContainerType.User })
                    : null;
                person.Animal = person.Photo is null ? XpRules.Animal(row.UserId) : null;
                person.Badges = badges.GetValueOrDefault(row.UserId) ?? [];
                return person;
            })];
        }

        private sealed class ScoreRow
        {
            public long UserId { get; set; }

            public long Score { get; set; }

            public DateTimeOffset LastXpAt { get; set; }

            public bool Hidden { get; set; }
        }
    }
}
