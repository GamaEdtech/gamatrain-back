namespace GamaEdtech.Application.Service
{
    using System;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// The admin's numbers: who plays, how much, whether they come back, what the reminder does, what sells and which
    /// questions trip players up. Read-only. See docs/business/practice-game.md, "Admin statistics".
    /// </summary>
    public sealed partial class PracticeService
    {
        private const int MinAnswersForHardest = 5;

        /// <summary>A reminder counts as followed when the player answered within this many hours after it was sent.</summary>
        private const int ReminderFollowHours = 6;

        public async Task<ResultData<PracticeStatsDto>> GetStatsAsync(int days)
        {
            try
            {
                days = Math.Clamp(days, 7, 90);
                var now = DateTimeOffset.UtcNow;
                var today = DateOnly.FromDateTime(now.UtcDateTime);
                var from = today.AddDays(-(days - 1));
                var fromTime = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();

                var dayRows = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.Day >= from.AddDays(-7))
                    .Select(t => new { t.UserId, t.Day, t.Seconds, t.Answered, t.Correct, GoalMet = t.GoalMetAt != null }).ToListAsync();
                var firstDays = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.Answered > 0)
                    .GroupBy(t => t.UserId).Select(t => new { UserId = t.Key, First = t.Min(x => x.Day) }).ToListAsync();
                var reminders = await uow.GetRepository<PracticeReminderLog>().GetManyQueryable(t => t.Day >= from && t.SentDate != null)
                    .Select(t => new { t.Day }).ToListAsync();
                var allAnswers = uow.GetRepository<PracticeAnswer>().GetManyQueryable(t => true);
                var followed = await uow.GetRepository<PracticeReminderLog>().GetManyQueryable(t => t.Day >= from && t.SentDate != null)
                    .CountAsync(t => allAnswers.Any(a => a.UserId == t.UserId && a.CreationDate > t.SentDate && a.CreationDate < t.SentDate!.Value.AddHours(ReminderFollowHours)));

                var inPeriod = dayRows.Where(t => t.Day >= from).ToList();
                var active = inPeriod.Where(t => t.Answered > 0).ToList();
                var newByDay = firstDays.Where(t => t.First >= from).GroupBy(t => t.First).ToDictionary(t => t.Key, t => t.Count());
                var playedDays = dayRows.Where(t => t.Answered > 0).Select(t => (t.UserId, t.Day)).ToHashSet();

                var stats = new PracticeStatsDto
                {
                    Days = days,
                    Daily = [.. Enumerable.Range(0, days).Select(from.AddDays).Select(d =>
                    {
                        var rows = active.Where(t => t.Day == d).ToList();
                        return new PracticeStatsDayDto
                        {
                            Day = d,
                            Active = rows.Count,
                            NewPlayers = newByDay.GetValueOrDefault(d),
                            Answers = rows.Sum(t => t.Answered),
                            Correct = rows.Sum(t => t.Correct),
                            GoalMet = rows.Count(t => t.GoalMet),
                            Minutes = rows.Sum(t => t.Seconds) / 60,
                            Reminders = reminders.Count(t => t.Day == d),
                        };
                    })],
                };

                var answers = active.Sum(t => t.Answered);
                stats.Totals = new()
                {
                    Players = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.Answered > 0).CountAsync(),
                    NewPlayers = newByDay.Values.Sum(),
                    ActiveToday = active.Count(t => t.Day == today),
                    Active7Days = dayRows.Where(t => t.Answered > 0 && t.Day >= today.AddDays(-6)).Select(t => t.UserId).Distinct().Count(),
                    Active30Days = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.Answered > 0 && t.Day >= today.AddDays(-29)).Select(t => t.UserId).Distinct().CountAsync(),
                    Rounds = await uow.GetRepository<PracticeRound>().GetManyQueryable(t => t.CreationDate >= fromTime && t.Answered > 0).CountAsync(),
                    Answers = answers,
                    Accuracy = PracticeRules.Percent(active.Sum(t => t.Correct), answers),
                    GoalRate = PracticeRules.Percent(active.Count(t => t.GoalMet), active.Count),
                    MinutesPerDay = active.Count == 0 ? 0 : Math.Round(active.Sum(t => t.Seconds) / 60.0 / active.Count, 1),
                    RemindersOn = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.Reminders).CountAsync(),
                    RemindersSent = reminders.Count,
                    ReminderReturnRate = PracticeRules.Percent(followed, reminders.Count),
                    ThemePurchases = await uow.GetRepository<ContentPurchase>().GetManyQueryable(t => t.ContentType == PurchasableContentType.PracticeTheme && t.CreationDate >= fromTime).CountAsync(),
                };

                // Retention: of the players whose first day is in the period and old enough, who played again.
                var cohort1 = firstDays.Where(t => t.First >= from && t.First < today).ToList();
                var cohort7 = firstDays.Where(t => t.First >= from && t.First <= today.AddDays(-7)).ToList();
                stats.Retention = new()
                {
                    Cohort1Day = cohort1.Count,
                    Day1 = PracticeRules.Percent(cohort1.Count(t => playedDays.Contains((t.UserId, t.First.AddDays(1)))), cohort1.Count),
                    Cohort7Day = cohort7.Count,
                    Day7 = PracticeRules.Percent(cohort7.Count(t => playedDays.Contains((t.UserId, t.First.AddDays(7)))), cohort7.Count),
                };

                stats.Streaks = await StreakBucketsAsync(stats.Totals.Players, now);
                stats.Themes = await ThemeStatsAsync();
                stats.Subjects = await SyllabusStatsAsync(fromTime);
                stats.HardestQuestions = await HardestQuestionsAsync(fromTime);
                stats.Reminders = new() { EnabledOnServer = RemindersEnabledOnServer, Paused = await RemindersPausedAsync() };
                return new(OperationResult.Succeeded) { Data = stats };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        private async Task<IReadOnlyList<PracticeStatsBucketDto>> StreakBucketsAsync(int players, DateTimeOffset now)
        {
            var recent = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-(PracticeRules.MaxFreezes + 2));
            var rows = await UnitOfWorkProvider.Value.CreateUnitOfWork().GetRepository<PracticePlayer>()
                .GetManyQueryable(t => t.Streak > 0 && t.LastGoalDay >= recent)
                .Select(t => new { t.Streak, t.LastGoalDay, t.Freezes, t.TimeZone }).ToListAsync();
            var streaks = rows.Select(t => PracticeRules.CurrentStreak(t.Streak, t.LastGoalDay, t.Freezes, PracticeRules.Today(now, t.TimeZone))).Where(t => t > 0).ToList();
            return
            [
                new() { Label = "No streak", Players = Math.Max(0, players - streaks.Count) },
                new() { Label = "1-2 days", Players = streaks.Count(t => t <= 2) },
                new() { Label = "3-6 days", Players = streaks.Count(t => t is >= 3 and <= 6) },
                new() { Label = "7-29 days", Players = streaks.Count(t => t is >= 7 and <= 29) },
                new() { Label = "30+ days", Players = streaks.Count(t => t >= 30) },
            ];
        }

        private async Task<IReadOnlyList<PracticeStatsThemeDto>> ThemeStatsAsync()
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var purchases = await uow.GetRepository<ContentPurchase>().GetManyQueryable(t => t.ContentType == PurchasableContentType.PracticeTheme)
                .GroupBy(t => t.ContentId).Select(t => new { t.Key, Count = t.Count() }).ToDictionaryAsync(t => t.Key, t => t.Count);
            var equipped = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.Answered > 0)
                .GroupBy(t => t.Theme).Select(t => new { t.Key, Count = t.Count() }).ToDictionaryAsync(t => t.Key, t => t.Count);
            return [.. PracticeRules.Themes.Select(t => new PracticeStatsThemeDto
            {
                Code = t.Code,
                Name = t.Name,
                Purchases = purchases.GetValueOrDefault(t.Id),
                Equipped = equipped.GetValueOrDefault(t.Code),
            })];
        }

        private async Task<IReadOnlyList<PracticeStatsSyllabusDto>> SyllabusStatsAsync(DateTimeOffset fromTime)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var rows = await uow.GetRepository<PracticeAnswer>().GetManyQueryable(t => t.CreationDate >= fromTime && t.SyllabusId != null)
                .GroupBy(t => t.SyllabusId!.Value)
                .Select(t => new { SyllabusId = t.Key, Answers = t.Count(), Correct = t.Count(x => x.IsCorrect), Players = t.Select(x => x.UserId).Distinct().Count() })
                .OrderByDescending(t => t.Answers).Take(10).ToListAsync();
            var titles = await TitlesAsync(uow, rows.Select(t => (int?)t.SyllabusId));
            return [.. rows.Select(t => new PracticeStatsSyllabusDto
            {
                SyllabusId = t.SyllabusId,
                Title = titles.GetValueOrDefault(t.SyllabusId),
                Answers = t.Answers,
                Players = t.Players,
                Accuracy = PracticeRules.Percent(t.Correct, t.Answers),
            })];
        }

        private async Task<IReadOnlyList<PracticeStatsQuestionDto>> HardestQuestionsAsync(DateTimeOffset fromTime)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var rows = await uow.GetRepository<PracticeAnswer>().GetManyQueryable(t => t.CreationDate >= fromTime)
                .GroupBy(t => t.QuestionId)
                .Select(t => new { QuestionId = t.Key, Answers = t.Count(), Correct = t.Count(x => x.IsCorrect) })
                .Where(t => t.Answers >= MinAnswersForHardest)
                .OrderBy(t => (double)t.Correct / t.Answers).ThenByDescending(t => t.Answers).Take(10).ToListAsync();
            List<long> ids = [.. rows.Select(t => t.QuestionId)];
            var questions = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => ids.Contains(t.Id))
                .Select(t => new { t.Id, t.Code, t.Question, t.CurriculumSyllabusId }).ToDictionaryAsync(t => t.Id);
            var titles = await TitlesAsync(uow, questions.Values.Select(t => t.CurriculumSyllabusId));
            return [.. rows.Select(t =>
            {
                var question = questions.GetValueOrDefault(t.QuestionId);
                var text = PracticeRules.PlainText(question?.Question);
                return new PracticeStatsQuestionDto
                {
                    QuestionId = t.QuestionId,
                    Code = question?.Code,
                    SyllabusTitle = question?.CurriculumSyllabusId is int s ? titles.GetValueOrDefault(s) : null,
                    Text = text.Length > 140 ? string.Concat(text.AsSpan(0, 139), "…") : text,
                    Answers = t.Answers,
                    Accuracy = PracticeRules.Percent(t.Correct, t.Answers),
                };
            })];
        }
    }
}
