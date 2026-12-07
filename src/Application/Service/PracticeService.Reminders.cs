namespace GamaEdtech.Application.Service
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Security.Cryptography;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.Email;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.DataProtection;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// The daily reminder email, only for players who turned it on. Sent at <see cref="PracticeRules.ReminderHour"/> in the
    /// player's time zone when a reminder is due (<see cref="PracticeRules.ReminderDue"/>), at most once a day. Off unless
    /// <c>PracticeReminders:Enabled</c> is true, so sandbox never emails real users; an admin can pause it. See
    /// docs/business/practice-game.md, "Reminder email".
    /// </summary>
    public sealed partial class PracticeService
    {
        private const string UnsubscribeProtectorPurpose = "PracticeReminderUnsubscribe";
        private const int DefaultMaxSendsPerRun = 500;

        /// <summary>Players last seen longer ago than this are not considered at all (the last reminder is at 7 days).</summary>
        private static readonly TimeSpan ReminderLookback = TimeSpan.FromDays(9);

        public async Task<ResultData<PracticeReminderRunDto>> SendRemindersAsync()
        {
            var run = new PracticeReminderRunDto();
            try
            {
                if (!RemindersEnabledOnServer || await RemindersPausedAsync())
                {
                    return new(OperationResult.Succeeded) { Data = run };
                }

                var now = DateTimeOffset.UtcNow;
                var max = configuration.Value.GetValue("PracticeReminders:MaxSendsPerRun", DefaultMaxSendsPerRun);
                var testRecipients = configuration.Value.GetSection("PracticeReminders:TestRecipients").Get<long[]>() ?? [];
                var due = await GetDueAsync(now, testRecipients, max);
                run.Candidates = due.Count;
                foreach (var (player, today, kind) in due)
                {
                    try
                    {
                        if (await SendOneAsync(player, today, kind, now))
                        {
                            run.Sent++;
                        }
                    }
                    catch (Exception exc)
                    {
                        run.Failed++;
                        Logger.Value.LogException(exc);
                    }
                }

                return new(OperationResult.Succeeded) { Data = run };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = run, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeReminderEmailDto>> PreviewReminderAsync(long userId)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var player = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.UserId == userId).FirstOrDefaultAsync();
                if (player is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["NotAPracticePlayer"] },] };
                }

                var today = PracticeRules.Today(now, player.TimeZone);
                // Nothing due today: still show the daily-goal email, with no kind, so the admin sees the layout.
                var due = Due(player, today);
                var email = await BuildReminderAsync(uow, player, today, due ?? PracticeReminderKind.DailyGoal);
                return new(OperationResult.Succeeded) { Data = new() { Kind = due?.Name, Subject = email.Subject, Html = email.Html } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> UnsubscribeAsync(long userId, [NotNull] string token)
        {
            try
            {
                string unprotected;
                try
                {
                    unprotected = dataProtectionProvider.Value.CreateProtector(UnsubscribeProtectorPurpose).Unprotect(token);
                }
                catch (CryptographicException)
                {
                    return NotValid<bool>("InvalidUnsubscribeToken");
                }

                if (!long.TryParse(unprotected, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tokenUserId) || tokenUserId != userId)
                {
                    return NotValid<bool>("InvalidUnsubscribeToken");
                }

                _ = await UnitOfWorkProvider.Value.CreateUnitOfWork().GetRepository<PracticePlayer>().GetManyQueryable(t => t.UserId == userId)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.Reminders, false));
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeReminderStatusDto>> GetReminderStatusAsync()
        {
            try
            {
                return new(OperationResult.Succeeded) { Data = new() { EnabledOnServer = RemindersEnabledOnServer, Paused = await RemindersPausedAsync() } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> SetRemindersPausedAsync(bool paused) =>
            await applicationSettingsService.Value.SetSettingAsync(nameof(ApplicationSettingsDto.PracticeRemindersPaused), paused ? bool.TrueString : null);

        /// <summary>The server's guard: off unless this environment's own settings turn it on (only production).</summary>
        private bool RemindersEnabledOnServer => configuration.Value.GetValue("PracticeReminders:Enabled", defaultValue: false);

        /// <summary>The admin's pause, read from the database (not the settings cache).</summary>
        private async Task<bool> RemindersPausedAsync()
        {
            var value = await UnitOfWorkProvider.Value.CreateUnitOfWork().GetRepository<ApplicationSettings, string>()
                .GetManyQueryable(t => t.Id == nameof(ApplicationSettingsDto.PracticeRemindersPaused)).Select(t => t.Value).FirstOrDefaultAsync();
            return bool.TryParse(value, out var paused) && paused;
        }

        /// <summary>
        /// Players with the reminder on, an email and a recent game, whose local time is the reminder hour, who have a
        /// reminder due and got none today.
        /// </summary>
        private async Task<List<(PracticePlayer Player, DateOnly Today, PracticeReminderKind Kind)>> GetDueAsync(DateTimeOffset now, long[] testRecipients, int max)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var since = now - ReminderLookback;
            var users = uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Enabled && t.Email != null && t.Email != string.Empty).Select(t => t.Id);
            var query = uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.Reminders && t.LastPlayedAt >= since && users.Contains(t.UserId));
            if (testRecipients.Length > 0)
            {
                query = query.Where(t => testRecipients.Contains(t.UserId));
            }

            var players = await query.ToListAsync();
            List<(PracticePlayer, DateOnly, PracticeReminderKind)> due = [];
            foreach (var player in players)
            {
                if (PracticeRules.LocalTime(now, player.TimeZone).Hour != PracticeRules.ReminderHour)
                {
                    continue;
                }

                var today = PracticeRules.Today(now, player.TimeZone);
                if (Due(player, today) is { } kind)
                {
                    due.Add((player, today, kind));
                }
            }

            List<long> ids = [.. due.Select(t => t.Item1.UserId)];
            var dayMin = now.UtcDateTime.Date.AddDays(-1);
            var sentToday = await uow.GetRepository<PracticeReminderLog>()
                .GetManyQueryable(t => ids.Contains(t.UserId) && t.Day >= DateOnly.FromDateTime(dayMin))
                .Select(t => new { t.UserId, t.Day }).ToListAsync();
            return [.. due.Where(t => !sentToday.Any(s => s.UserId == t.Item1.UserId && s.Day == t.Item2)).Take(max)];
        }

        private static PracticeReminderKind? Due(PracticePlayer player, DateOnly today) => PracticeRules.ReminderDue(today, player.LastGoalDay,
            player.LastPlayedAt is { } played ? PracticeRules.Today(played, player.TimeZone) : null,
            PracticeRules.CurrentStreak(player.Streak, player.LastGoalDay, player.Freezes, today));

        /// <summary>One player's reminder. The log row goes first: its unique (UserId, Day) index stops a second run sending
        /// the same day; a failed send removes it so the next run retries.</summary>
        private async Task<bool> SendOneAsync(PracticePlayer player, DateOnly today, PracticeReminderKind kind, DateTimeOffset now)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var log = new PracticeReminderLog { UserId = player.UserId, Day = today, Kind = kind, CreationDate = now };
            uow.GetRepository<PracticeReminderLog>().Add(log);
            try
            {
                _ = await uow.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                return false;
            }

            var email = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == player.UserId).Select(t => t.Email).FirstAsync();
            var content = await BuildReminderAsync(uow, player, today, kind);
            try
            {
                var sent = await emailService.Value.SendEmailAsync(new SendEmailRequestDto
                {
                    From = emailService.Value.GetNoReplyEmail(),
                    Subject = content.Subject,
                    Body = content.Html,
                    EmailAddresses = [email!],
                });
                if (sent.OperationResult != OperationResult.Succeeded)
                {
                    throw new InvalidOperationException($"Practice reminder to user {player.UserId} failed: {string.Join(", ", sent.Errors?.Select(t => t.Message) ?? [])}");
                }
            }
            catch
            {
                _ = await uow.GetRepository<PracticeReminderLog>().GetManyQueryable(t => t.Id == log.Id).ExecuteDeleteAsync();
                throw;
            }

            log.SentDate = DateTimeOffset.UtcNow;
            _ = uow.GetRepository<PracticeReminderLog>().Update(log);
            _ = await uow.SaveChangesAsync();
            return true;
        }

        private async Task<PracticeEmailBuilder.Email> BuildReminderAsync(IUnitOfWork uow, PracticePlayer player, DateOnly today, PracticeReminderKind kind)
        {
            var firstName = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == player.UserId).Select(t => t.FirstName).FirstOrDefaultAsync();
            var day = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.UserId == player.UserId && t.Day == today).FirstOrDefaultAsync();
            var level = PracticeRules.LevelOf(player.Xp);
            var site = (configuration.Value.GetValue<string>("PracticeReminders:SiteUrl") ?? configuration.Value.GetValue<string>("WeeklyReport:SiteUrl") ?? "https://gamatrain.com").TrimEnd('/');
            var token = dataProtectionProvider.Value.CreateProtector(UnsubscribeProtectorPurpose).Protect(player.UserId.ToString(CultureInfo.InvariantCulture));
            var unsubscribeBase = configuration.Value.GetValue<string>("Notifications:UnsubscribeBaseUrl") ?? $"{site}/unsubscribe";
            var subject = player.SyllabusId is int s ? (await TitlesAsync(uow, [s])).GetValueOrDefault(s) : null;
            return PracticeEmailBuilder.Reminder(new()
            {
                Kind = kind,
                FirstName = firstName,
                Streak = PracticeRules.CurrentStreak(player.Streak, player.LastGoalDay, player.Freezes, today),
                Freezes = player.Freezes,
                GoalMinutes = player.GoalMinutes,
                SecondsToday = day?.Seconds ?? 0,
                Level = level,
                XpToNextLevel = PracticeRules.LevelStart(level + 1) - player.Xp,
                SyllabusTitle = subject,
                Teaser = await TeaserAsync(uow, player.SyllabusId),
                GameUrl = $"{site}/game/alpha",
                UnsubscribeUrl = $"{unsubscribeBase}?type=practice-reminder&userId={player.UserId}&token={Uri.EscapeDataString(token)}",
                Site = site,
            });
        }

        /// <summary>A short, text-only question from the player's subject to tempt them back; null when none fits.</summary>
        private static async Task<PracticeEmailBuilder.Teaser?> TeaserAsync(IUnitOfWork uow, int? syllabusId)
        {
            if (syllabusId is not int subject)
            {
                return null;
            }

            var candidates = await Playable(uow).Where(t => t.CurriculumSyllabusId == subject
                    && (t.QuestionFile == null || t.QuestionFile == string.Empty || t.QuestionFile == "0")
                    && (t.FileA == null || t.FileA == string.Empty || t.FileA == "0"))
                .OrderBy(t => Guid.NewGuid()).Take(20).ToListAsync();
            var pick = candidates.FirstOrDefault(t => !IsBoss(t));
            return pick is null ? null : new(PracticeRules.PlainText(ExamQuestionText.SplitTitle(pick.Question).Question),
                [PracticeRules.PlainText(pick.AnswerA), PracticeRules.PlainText(pick.AnswerB), PracticeRules.PlainText(pick.AnswerC), PracticeRules.PlainText(pick.AnswerD)]);
        }
    }
}
