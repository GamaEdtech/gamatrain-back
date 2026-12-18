namespace GamaEdtech.Application.Service
{
    using System;
    using System.Linq;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Books XP: the week's row (<c>LeaderboardWeeks</c>), the lifetime total on the user, and the weekly group seat. Called
    /// by <c>TransactionService</c> for points that earn XP and by the practice game for its answers. See
    /// docs/business/leaderboard.md.
    /// </summary>
    public class XpService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<XpService>> localizer, Lazy<ILogger<XpService>> logger)
        : LocalizableServiceBase<XpService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IXpService
    {
        // One batch, so concurrent XP for the same user can't lose an update: the row is changed in place, and a missing row is
        // inserted (another request inserting it at the same moment turns the insert into the update). Floors at 0.
        private const string UpsertSql = """
            UPDATE LeaderboardWeeks
               SET Xp = CASE WHEN Xp + @amount < 0 THEN 0 ELSE Xp + @amount END,
                   PracticeXp = CASE WHEN PracticeXp + @practice < 0 THEN 0 ELSE PracticeXp + @practice END,
                   LastXpAt = @now
             WHERE UserId = @userId AND WeekStart = @week;
            IF @@ROWCOUNT = 0 AND @amount > 0
            BEGIN
                BEGIN TRY
                    INSERT INTO LeaderboardWeeks (UserId, WeekStart, Xp, PracticeXp, LastXpAt, TopZone)
                    VALUES (@userId, @week, @amount, @practice, @now, 0);
                END TRY
                BEGIN CATCH
                    IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;
                    UPDATE LeaderboardWeeks
                       SET Xp = Xp + @amount, PracticeXp = PracticeXp + @practice, LastXpAt = @now
                     WHERE UserId = @userId AND WeekStart = @week;
                END CATCH
            END;
            UPDATE ApplicationUsers SET Xp = CASE WHEN Xp + @amount < 0 THEN 0 ELSE Xp + @amount END WHERE Id = @userId;
            """;

        public async Task<ResultData<bool>> AddAsync(IUnitOfWork uow, long userId, XpSource source, int amount, DateTimeOffset now)
        {
            ArgumentNullException.ThrowIfNull(uow);
            try
            {
                if (amount == 0 || userId <= 0)
                {
                    return new(OperationResult.Succeeded) { Data = false };
                }

                var week = XpRules.WeekStart(now);
                _ = await uow.ExecuteSqlCommandAsync(UpsertSql,
                [
                    ("@userId", userId),
                    ("@week", week.ToDateTime(TimeOnly.MinValue)),
                    ("@amount", amount),
                    ("@practice", source == XpSource.Practice ? amount : 0),
                    ("@now", now),
                ]);

                if (amount > 0)
                {
                    await JoinGroupAsync(uow, userId, week, now);
                }

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                // XP never blocks what earned it: the answer, contribution or exam is already saved.
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>
        /// Seats the user in a group for the week if they have none: the open group of the nearest activity band, else a new
        /// one. Teachers, staff and service accounts never join (they aren't ranked).
        /// </summary>
        private static async Task JoinGroupAsync(IUnitOfWork uow, long userId, DateOnly week, DateTimeOffset now)
        {
            var weeks = uow.GetRepository<LeaderboardWeek>();
            if (!await weeks.AnyAsync(t => t.UserId == userId && t.WeekStart == week && t.GroupId == null))
            {
                return;
            }

            if (!await uow.GetRepository<Domain.Entity.Identity.ApplicationUser>().GetManyQueryable(LeaderboardService.Ranked).AnyAsync(t => t.Id == userId))
            {
                return;
            }

            var lastWeek = week.AddDays(-7);
            var band = XpRules.Band(await weeks.GetManyQueryable(t => t.UserId == userId && t.WeekStart == lastWeek).Select(t => t.Xp).FirstOrDefaultAsync());
            var groups = uow.GetRepository<LeaderboardGroup>();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var open = await groups.GetManyQueryable(t => t.WeekStart == week && t.Members < XpRules.GroupSize && t.ClosedAt == null)
                    .Select(t => new { t.Id, t.Band }).ToListAsync();
                var pick = open.OrderBy(t => Math.Abs(t.Band - band)).ThenBy(t => t.Id).FirstOrDefault();
                long groupId;
                if (pick is null)
                {
                    var group = new LeaderboardGroup { WeekStart = week, Band = band, Members = 1, CreationDate = now };
                    groups.Add(group);
                    _ = await uow.SaveChangesAsync();
                    groupId = group.Id;
                }
                else
                {
                    // Guarded on the cap: of two students taking the last seat at once, one gets it and the other looks again.
                    var took = await groups.GetManyQueryable(t => t.Id == pick.Id && t.Members < XpRules.GroupSize)
                        .ExecuteUpdateAsync(t => t.SetProperty(p => p.Members, p => p.Members + 1));
                    if (took == 0)
                    {
                        continue;
                    }

                    groupId = pick.Id;
                }

                var seated = await weeks.GetManyQueryable(t => t.UserId == userId && t.WeekStart == week && t.GroupId == null)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.GroupId, groupId));
                if (seated == 0)
                {
                    // Seated meanwhile by another request of the same user: give the seat back.
                    _ = await groups.GetManyQueryable(t => t.Id == groupId).ExecuteUpdateAsync(t => t.SetProperty(p => p.Members, p => p.Members - 1));
                }

                return;
            }
        }
    }
}
