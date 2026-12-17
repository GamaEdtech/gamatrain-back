namespace GamaEdtech.Application.Service
{
    using System;
    using System.Linq;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Leaderboard;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Badges: counts what the user did (stored data only), records each badge the first time its goal is reached, and keeps
    /// it. Checked when the user looks at their badges, when a week closes and before the weekly report, so a badge is never
    /// missed by someone who doesn't open the site. See docs/business/leaderboard.md, "Badges".
    /// </summary>
    public class BadgeService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<BadgeService>> localizer, Lazy<ILogger<BadgeService>> logger)
        : LocalizableServiceBase<BadgeService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IBadgeService
    {
        public async Task<ResultData<BadgesDto>> GetMineAsync(long userId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var counters = await CountersAsync(uow, userId);
                _ = await RecordAsync(uow, userId, counters);
                var earned = await uow.GetRepository<UserBadge>().GetManyQueryable(t => t.UserId == userId)
                    .Select(t => new { t.Code, t.EarnedAt, t.SeenAt }).ToListAsync();
                var byCode = earned.ToDictionary(t => t.Code);
                var progress = BadgeRules.Evaluate(counters);
                var next = BadgeRules.Next(progress, byCode.Keys.ToHashSet());

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Badges = [.. progress.Select(t =>
                        {
                            var mine = byCode.GetValueOrDefault(t.Badge.Code);
                            return new BadgeDto
                            {
                                Code = t.Badge.Code,
                                Family = t.Badge.Family,
                                Name = BadgeRules.Label(t.Badge),
                                Tier = t.Badge.Tier,
                                Goal = t.Badge.Goal,
                                Value = Math.Min(t.Value, t.Badge.Goal),
                                Unit = t.Badge.Unit,
                                Earned = mine is not null,
                                EarnedAt = mine?.EarnedAt,
                                IsNew = mine is not null && mine.SeenAt is null,
                            };
                        })],
                        Earned = earned.Count,
                        NextCode = next?.Badge.Code,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<int>> MarkSeenAsync(long userId)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var count = await UnitOfWorkProvider.Value.CreateUnitOfWork().GetRepository<UserBadge>()
                    .GetManyQueryable(t => t.UserId == userId && t.SeenAt == null)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.SeenAt, now));
                return new(OperationResult.Succeeded) { Data = count };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<IReadOnlyList<string>>> EvaluateAsync(long userId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                return new(OperationResult.Succeeded) { Data = await RecordAsync(uow, userId, await CountersAsync(uow, userId)) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        private static async Task<IReadOnlyList<string>> RecordAsync(IUnitOfWork uow, long userId, BadgeCounters counters)
        {
            var repository = uow.GetRepository<UserBadge>();
            var have = await repository.GetManyQueryable(t => t.UserId == userId).Select(t => t.Code).ToListAsync();
            var reached = BadgeRules.Evaluate(counters).Where(t => t.Earned && !have.Contains(t.Badge.Code)).Select(t => t.Badge.Code).ToList();
            if (reached.Count == 0)
            {
                return [];
            }

            var now = DateTimeOffset.UtcNow;
            foreach (var code in reached)
            {
                repository.Add(new() { UserId = userId, Code = code, EarnedAt = now });
            }

            try
            {
                _ = await uow.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Recorded at the same moment by another request (the unique user+code index): those badges are earned either way.
                return [];
            }

            return reached;
        }

        /// <summary>Everything the badges count, from what is stored. Only finished, approved or published things count.</summary>
        private static async Task<BadgeCounters> CountersAsync(IUnitOfWork uow, long userId)
        {
            var schoolHelps = await uow.GetRepository<Contribution>().GetManyQueryable(t => t.CreationUserId == userId && t.Status == Status.Confirmed
                && (t.CategoryType == CategoryType.School || t.CategoryType == CategoryType.SchoolComment || t.CategoryType == CategoryType.SchoolImage
                    || t.CategoryType == CategoryType.SchoolIssues)).CountAsync();
            var exams = await uow.GetRepository<ExamAttempt>().GetManyQueryable(t => t.UserId == userId && t.Status == 1).CountAsync();
            var comments = await uow.GetRepository<PostComment>().GetManyQueryable(t => t.CreationUserId == userId && t.Status == Status.Confirmed).CountAsync();
            var reviews = await uow.GetRepository<ExamReview>().GetManyQueryable(t => t.UserId == userId && t.Status == Status.Confirmed).CountAsync();
            var posts = await uow.GetRepository<Post>().GetManyQueryable(t => t.CreationUserId == userId && t.Status == Status.Confirmed).CountAsync();
            var papers = await uow.GetRepository<PastPaper>().GetManyQueryable(t => t.OwnerUserId == userId && t.Status == PastPaperStatus.Confirmed).CountAsync();
            var streak = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.UserId == userId).Select(t => (int?)t.LongestStreak).FirstOrDefaultAsync();
            var weeks = uow.GetRepository<LeaderboardWeek>().GetManyQueryable(t => t.UserId == userId && t.TopZone);
            var topZone = await weeks.CountAsync();
            var wins = await weeks.CountAsync(t => t.FinalRank == 1);

            return new(schoolHelps, exams, comments + reviews, posts + papers, streak ?? 0, topZone, wins);
        }
    }
}
