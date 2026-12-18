namespace GamaEdtech.Application.Service
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Linq;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.DataProtection;
    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Caching.Distributed;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// The practice game. Questions come from the question bank (<see cref="ExamQuestion"/>: published, four-choice, with
    /// a right answer); a round is served without answers and every answer is checked here, so XP, goals and streaks can't
    /// be claimed by the browser. Every XP of the game also counts on the site's leaderboard (<see cref="IXpService"/>); XP is
    /// never spendable. See docs/business/practice-game.md and docs/business/leaderboard.md.
    /// </summary>
    public sealed partial class PracticeService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<PracticeService>> localizer, Lazy<ILogger<PracticeService>> logger, Lazy<IFileService> fileService
        , Lazy<ICacheProvider> cacheProvider, Lazy<IContentPurchaseService> contentPurchaseService, Lazy<IEmailService> emailService
        , Lazy<IDataProtectionProvider> dataProtectionProvider, Lazy<IConfiguration> configuration, Lazy<IApplicationSettingsService> applicationSettingsService
        , Lazy<IXpService> xpService)
        : LocalizableServiceBase<PracticeService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IPracticeService
    {
        private const byte FourChoice = 1;
        private const byte Published = 1;

        public async Task<ResultData<PracticeProfileDto>> GetProfileAsync(long userId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var player = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.UserId == userId).FirstOrDefaultAsync();
                return new(OperationResult.Succeeded) { Data = await BuildProfileAsync(uow, userId, player) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<IReadOnlyList<PracticeCatalogItemDto>>> GetCatalogAsync(int? qualificationId)
        {
            try
            {
                // The game plays the GAMA board only: Gamatrain's own curriculum, the master board.
                if (await GamaBoardIdAsync(UnitOfWorkProvider.Value.CreateUnitOfWork()) is not int boardId)
                {
                    return new(OperationResult.Succeeded) { Data = [] };
                }

                var key = $"Practice:v2:catalog:{boardId}:{qualificationId}";
                var items = await cacheProvider.Value.GetAsync<List<PracticeCatalogItemDto>>(key, () => LoadCatalogAsync(boardId, qualificationId),
                    new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30) });
                return new(OperationResult.Succeeded) { Data = items ?? [] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeRoundDto>> StartRoundAsync([NotNull] PracticeRoundRequestDto requestDto)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var player = await GetOrCreatePlayerAsync(uow, requestDto.UserId, now);
                if (PracticeRules.NormalizeTimeZone(requestDto.TimeZone) is { } zone)
                {
                    player.TimeZone = zone;
                }

                if (await GamaBoardIdAsync(uow) is not int boardId)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["NoPracticeQuestions"] },] };
                }

                player.BoardId = boardId;
                player.QualificationId = requestDto.QualificationId;
                player.SyllabusId = requestDto.SyllabusId;

                var pool = Filter(Playable(uow), boardId, requestDto.QualificationId, requestDto.SyllabusId);
                var (picked, review) = await PickQuestionsAsync(uow, requestDto.UserId, pool, now);
                if (picked.Count == 0)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["NoPracticeQuestions"] },] };
                }

                var questions = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => picked.Contains(t.Id)).ToListAsync();
                var subjects = await TitlesAsync(uow, questions.Select(t => t.CurriculumSyllabusId));
                var scenarios = await ConfirmedScenariosAsync(uow, picked);
                var served = questions.Select(t => ToQuestion(t, review.Contains(t.Id), subjects, scenarios.GetValueOrDefault(t.Id))).ToList();

                // Quick questions first, review ones mixed in, the boss questions last: the round ends on its big moment.
                var ordered = served.Where(t => !t.IsBoss).OrderBy(_ => Guid.NewGuid()).Concat(served.Where(t => t.IsBoss)).ToList();
                var round = new PracticeRound
                {
                    UserId = requestDto.UserId,
                    BoardId = boardId,
                    QualificationId = requestDto.QualificationId,
                    SyllabusId = requestDto.SyllabusId,
                    QuestionIds = string.Join(',', ordered.Select(t => t.Id.ToString(CultureInfo.InvariantCulture))),
                    CreationDate = now,
                };
                uow.GetRepository<PracticeRound>().Add(round);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = new() { RoundId = round.Id, Questions = ordered } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeAnswerResultDto>> AnswerAsync([NotNull] PracticeAnswerRequestDto requestDto)
        {
            try
            {
                if (requestDto.Choice is < 1 or > 4)
                {
                    return NotValid<PracticeAnswerResultDto>("InvalidPracticeChoice");
                }

                var now = DateTimeOffset.UtcNow;
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var round = await uow.GetRepository<PracticeRound>()
                    .GetManyQueryable(t => t.Id == requestDto.RoundId && t.UserId == requestDto.UserId, tracking: true).FirstOrDefaultAsync();
                if (round is null || round.FinishedAt is not null || now - round.CreationDate > PracticeRules.RoundLifetime)
                {
                    return NotValid<PracticeAnswerResultDto>("PracticeRoundClosed");
                }

                if (!RoundQuestionIds(round).Contains(requestDto.QuestionId))
                {
                    return NotValid<PracticeAnswerResultDto>("QuestionNotInRound");
                }

                if (await uow.GetRepository<PracticeAnswer>().AnyAsync(t => t.RoundId == round.Id && t.QuestionId == requestDto.QuestionId))
                {
                    // Sent again (a retry after a lost response, a reloaded page): the first answer stands, and is shown again.
                    return await RepeatAnswerAsync(round.Id, requestDto.QuestionId, requestDto.UserId, now);
                }

                var question = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => t.Id == requestDto.QuestionId).FirstOrDefaultAsync();
                if (question?.TrueAnswer is not byte trueAnswer)
                {
                    return NotValid<PracticeAnswerResultDto>("QuestionNotInRound");
                }

                var player = await GetOrCreatePlayerAsync(uow, requestDto.UserId, now);
                var levelBefore = PracticeRules.LevelOf(player.Xp);
                var correct = requestDto.Choice == trueAnswer;
                var seconds = PracticeRules.ClampSeconds(requestDto.Seconds);
                var xp = PracticeRules.AnswerXp(correct, round.Combo, question.Level, IsBoss(question), seconds);

                // Getting right a question you got wrong before (and never right since) earns a little extra: fixing mistakes is
                // the learning the leaderboard rewards.
                var answers = uow.GetRepository<PracticeAnswer>().GetManyQueryable(t => t.UserId == requestDto.UserId && t.QuestionId == requestDto.QuestionId);
                var fixedMistake = correct && await answers.AnyAsync(t => !t.IsCorrect) && !await answers.AnyAsync(t => t.IsCorrect);
                if (fixedMistake)
                {
                    xp += XpRules.FixMistakeBonus;
                }

                round.Answered++;
                round.Correct += correct ? 1 : 0;
                round.Combo = correct ? round.Combo + 1 : 0;
                round.BestCombo = Math.Max(round.BestCombo, round.Combo);
                round.Xp += xp;

                var today = PracticeRules.Today(now, player.TimeZone);
                var day = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.UserId == player.UserId && t.Day == today, tracking: true).FirstOrDefaultAsync();
                if (day is null)
                {
                    day = new() { UserId = player.UserId, Day = today, CreationDate = now };
                    uow.GetRepository<PracticeDay>().Add(day);
                }

                day.Seconds += seconds;
                day.Answered++;
                day.Correct += correct ? 1 : 0;
                day.Xp += xp;

                var result = new PracticeAnswerResultDto
                {
                    IsCorrect = correct,
                    CorrectChoice = trueAnswer,
                    Explanation = string.IsNullOrWhiteSpace(question.AnswerFull) ? null : question.AnswerFull,
                    ExplanationImage = ImageUrl(question.AnswerFullFile),
                    Xp = xp,
                    Combo = round.Combo,
                    FixedMistake = fixedMistake,
                };

                var goalSeconds = player.GoalMinutes * 60;
                if (day.GoalMetAt is null && day.Seconds >= goalSeconds)
                {
                    day.GoalMetAt = now;
                    day.Xp += PracticeRules.GoalBonusXp;
                    result.BonusXp = PracticeRules.GoalBonusXp;
                    result.GoalJustMet = true;

                    var change = PracticeRules.MeetGoal(player.Streak, player.LastGoalDay, player.Freezes, today);
                    player.Streak = change.Streak;
                    player.Freezes = (byte)change.Freezes;
                    player.LastGoalDay = today;
                    player.LongestStreak = Math.Max(player.LongestStreak, change.Streak);
                    result.FreezeEarned = change.FreezeEarned;
                    result.FreezesUsed = change.FreezesUsed;
                }

                player.Xp += xp + result.BonusXp;
                player.Answered++;
                player.Correct += correct ? 1 : 0;
                player.BestCombo = Math.Max(player.BestCombo, round.Combo);
                player.LastPlayedAt = now;

                uow.GetRepository<PracticeAnswer>().Add(new()
                {
                    RoundId = round.Id,
                    UserId = player.UserId,
                    QuestionId = question.Id,
                    SyllabusId = question.CurriculumSyllabusId,
                    Choice = (byte)requestDto.Choice,
                    IsCorrect = correct,
                    Seconds = seconds,
                    Xp = xp,
                    CreationDate = now,
                });

                try
                {
                    _ = await uow.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    // The same answer sent twice at once (the unique round+question index): nothing from this request was
                    // saved; the one that was is shown. Today's row made meanwhile leaves no answer: the client asks again.
                    return await RepeatAnswerAsync(round.Id, requestDto.QuestionId, requestDto.UserId, now);
                }

                _ = await xpService.Value.AddAsync(uow, player.UserId, XpSource.Practice, xp + result.BonusXp, now);

                result.TotalXp = player.Xp;
                result.Level = PracticeRules.LevelOf(player.Xp);
                result.LeveledUp = result.Level > levelBefore;
                result.Today = Today(day, goalSeconds);
                result.Streak = PracticeRules.CurrentStreak(player.Streak, player.LastGoalDay, player.Freezes, today);
                return new(OperationResult.Succeeded) { Data = result };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeRoundSummaryDto>> FinishRoundAsync(long userId, long roundId)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var round = await uow.GetRepository<PracticeRound>().GetManyQueryable(t => t.Id == roundId && t.UserId == userId, tracking: true).FirstOrDefaultAsync();
                if (round is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["PracticeRoundClosed"] },] };
                }

                var player = await GetOrCreatePlayerAsync(uow, userId, now);
                var summary = new PracticeRoundSummaryDto
                {
                    Questions = RoundQuestionIds(round).Count,
                    Answered = round.Answered,
                    Correct = round.Correct,
                    BestCombo = round.BestCombo,
                };

                if (round.FinishedAt is null)
                {
                    var before = Stats(player);
                    round.FinishedAt = now;
                    if (round.Answered > 0)
                    {
                        player.Rounds++;
                    }

                    summary.Perfect = round.Answered >= PracticeRules.PerfectRoundMinAnswers && round.Correct == round.Answered;
                    if (summary.Perfect)
                    {
                        summary.PerfectBonus = PracticeRules.PerfectRoundBonusXp;
                        round.Xp += summary.PerfectBonus;
                        player.Xp += summary.PerfectBonus;
                        player.PerfectRounds++;
                        var today = PracticeRules.Today(now, player.TimeZone);
                        var day = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.UserId == userId && t.Day == today, tracking: true).FirstOrDefaultAsync();
                        day?.Xp += summary.PerfectBonus;
                    }

                    _ = await uow.SaveChangesAsync();
                    _ = await xpService.Value.AddAsync(uow, userId, XpSource.Practice, summary.PerfectBonus, now);
                    summary.NewBadges = PracticeRules.NewBadges(before, Stats(player));
                }

                summary.Xp = round.Xp;
                summary.TotalXp = player.Xp;
                summary.Level = PracticeRules.LevelOf(player.Xp);
                return new(OperationResult.Succeeded) { Data = summary };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeProfileDto>> UpdateSettingsAsync([NotNull] PracticeSettingsRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var player = await GetOrCreatePlayerAsync(uow, requestDto.UserId, DateTimeOffset.UtcNow);
                if (requestDto.Reminders is bool reminders)
                {
                    player.Reminders = reminders;
                }

                if (requestDto.GoalMinutes is not null)
                {
                    player.GoalMinutes = (byte)PracticeRules.NormalizeGoal(requestDto.GoalMinutes);
                }

                if (PracticeRules.NormalizeTimeZone(requestDto.TimeZone) is { } zone)
                {
                    player.TimeZone = zone;
                }

                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = await BuildProfileAsync(uow, requestDto.UserId, player) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeLeaderboardDto>> GetLeaderboardAsync(long userId)
        {
            try
            {
                var weekStart = PracticeRules.WeekStart(DateOnly.FromDateTime(DateTime.UtcNow));
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                // The same people as the site's leaderboard: a teacher or staff member may play, but takes no student's place.
                var ranked = uow.GetRepository<ApplicationUser>().GetManyQueryable(LeaderboardService.Ranked).Select(t => t.Id);
                var played = uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.Day >= weekStart && t.Xp > 0);
                var week = played.Where(t => ranked.Contains(t.UserId))
                    .GroupBy(t => t.UserId).Select(t => new { UserId = t.Key, Xp = t.Sum(x => x.Xp) });
                var top = await week.OrderByDescending(t => t.Xp).ThenBy(t => t.UserId).Take(20).ToListAsync();
                var topIds = top.Select(t => t.UserId).ToList();
                // Shown like on the site's leaderboard: the @handle of a public profile, else an alias; never a real name.
                var names = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => topIds.Contains(t.Id))
                    .Select(t => new { t.Id, t.Handle, t.ProfileVisibility, t.HideFromLeaderboards }).ToDictionaryAsync(t => t.Id);

                var mine = await played.Where(t => t.UserId == userId).SumAsync(t => (int?)t.Xp);
                int? myRank = mine is int my and > 0 && await ranked.ContainsAsync(userId) ? await week.CountAsync(t => t.Xp > my) + 1 : null;
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        WeekStart = weekStart,
                        MyXp = mine ?? 0,
                        MyRank = myRank,
                        Entries = [.. top.Select((t, i) => new PracticeLeaderboardEntryDto
                        {
                            Rank = i + 1,
                            Xp = t.Xp,
                            IsMe = t.UserId == userId,
                            Name = names.TryGetValue(t.UserId, out var name)
                                ? XpRules.ShownName(t.UserId, name.Handle, name.ProfileVisibility == ProfileVisibility.Public, name.HideFromLeaderboards, t.UserId == userId)
                                : XpRules.Alias(t.UserId),
                        })],
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>Published four-choice questions with a right answer: the only ones the game serves.</summary>
        internal static IQueryable<ExamQuestion> Playable(IUnitOfWork uow) => uow.GetRepository<ExamQuestion>()
            .GetManyQueryable(t => t.Status == Published && t.Type == FourChoice && t.TrueAnswer >= 1 && t.TrueAnswer <= 4 && t.Question != null && t.Question != string.Empty);

        /// <summary>The GAMA board: the one master board, when it is enabled.</summary>
        private static Task<int?> GamaBoardIdAsync(IUnitOfWork uow) => uow.GetRepository<CurriculumBoard, int>()
            .GetManyQueryable(t => t.IsMaster && t.IsEnabled).Select(t => (int?)t.Id).FirstOrDefaultAsync();

        private static IQueryable<ExamQuestion> Filter(IQueryable<ExamQuestion> query, int boardId, int? qualificationId, int? syllabusId)
        {
            // Always within the board, so a subject or grade id of another board plays nothing.
            query = query.Where(t => t.CurriculumBoardId == boardId);
            if (syllabusId is int subject)
            {
                return query.Where(t => t.CurriculumSyllabusId == subject);
            }

            if (qualificationId is int grade)
            {
                query = query.Where(t => t.CurriculumQualificationId == grade);
            }

            return query;
        }

        /// <summary>
        /// The round's questions: up to <see cref="PracticeRules.MaxReviewPerRound"/> the player got wrong before and hasn't
        /// got right since, then new ones not answered right lately; a small subject that runs out repeats older ones.
        /// </summary>
        private static async Task<(List<long> Questions, HashSet<long> Review)> PickQuestionsAsync(IUnitOfWork uow, long userId, IQueryable<ExamQuestion> pool, DateTimeOffset now)
        {
            var answers = uow.GetRepository<PracticeAnswer>().GetManyQueryable(t => t.UserId == userId);
            var rightEver = answers.Where(t => t.IsCorrect).Select(t => t.QuestionId);
            var wrongBefore = answers.Where(t => !t.IsCorrect && t.CreationDate < now.AddHours(-12)).Select(t => t.QuestionId);
            var review = await pool.Where(t => wrongBefore.Contains(t.Id) && !rightEver.Contains(t.Id))
                .OrderBy(t => Guid.NewGuid()).Select(t => t.Id).Take(PracticeRules.MaxReviewPerRound).ToListAsync();

            var since = now - PracticeRules.RecentCorrectWindow;
            var recentRight = answers.Where(t => t.IsCorrect && t.CreationDate >= since).Select(t => t.QuestionId);
            var wanted = PracticeRules.RoundSize - review.Count;
            var fresh = await pool.Where(t => !recentRight.Contains(t.Id) && !review.Contains(t.Id))
                .OrderBy(t => Guid.NewGuid()).Select(t => t.Id).Take(wanted).ToListAsync();
            if (fresh.Count < wanted)
            {
                List<long> taken = [.. review, .. fresh];
                fresh.AddRange(await pool.Where(t => !taken.Contains(t.Id)).OrderBy(t => Guid.NewGuid()).Select(t => t.Id).Take(wanted - fresh.Count).ToListAsync());
            }

            return ([.. review, .. fresh], [.. review]);
        }

        private PracticeQuestionDto ToQuestion(ExamQuestion question, bool review, IReadOnlyDictionary<int, string?> subjects, PracticeScenarioDto? scenario)
        {
            var boss = IsBoss(question);
            var (title, text) = ExamQuestionText.SplitTitle(question.Question);
            var options = new (string? Text, string? File)[] { (question.AnswerA, question.FileA), (question.AnswerB, question.FileB), (question.AnswerC, question.FileC), (question.AnswerD, question.FileD) };
            return new()
            {
                Id = question.Id,
                Title = string.IsNullOrWhiteSpace(title) ? null : title,
                Text = text,
                Image = ImageUrl(question.QuestionFile),
                IsBoss = boss,
                IsReview = review,

                // A boss plays as a card: its options don't fit on a scenario's items.
                Scenario = boss ? null : scenario,
                SyllabusTitle = question.CurriculumSyllabusId is int subject ? subjects.GetValueOrDefault(subject) : null,
                Options = [.. options.Select((t, i) => new PracticeOptionDto { Number = i + 1, Text = t.Text, Image = ImageUrl(t.File) })],
            };
        }

        private static bool IsBoss(ExamQuestion question) => PracticeRules.IsBoss(ExamQuestionText.SplitTitle(question.Question).Question,
            HasFile(question.QuestionFile) || HasFile(question.FileA) || HasFile(question.FileB) || HasFile(question.FileC) || HasFile(question.FileD),
            [question.AnswerA, question.AnswerB, question.AnswerC, question.AnswerD]);

        private static bool HasFile(string? file) => !string.IsNullOrWhiteSpace(file) && file != "0";

        private string? ImageUrl(string? file) => HasFile(file)
            ? fileService.Value.GetStaticFileUrl(new() { FileId = file!.Trim(), ContainerType = ContainerType.ExamImage })
            : null;

        private async Task<List<PracticeCatalogItemDto>?> LoadCatalogAsync(int boardId, int? qualificationId)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var pool = Playable(uow).Where(t => t.CurriculumBoardId == boardId);
            var keys = qualificationId is null
                ? pool.Select(t => t.CurriculumQualificationId)
                : pool.Where(t => t.CurriculumQualificationId == qualificationId).Select(t => t.CurriculumSyllabusId);
            var counts = (await keys.Where(t => t != null).GroupBy(t => t!.Value).Select(t => new { t.Key, Count = t.Count() }).ToListAsync())
                .Select(t => (Id: t.Key, t.Count)).ToList();

            List<int> ids = [.. counts.Select(t => t.Id)];
            var names = qualificationId is null ? await QualificationNamesAsync(uow, ids) : await SyllabusNamesAsync(uow, ids);
            return [.. counts.Where(t => names.ContainsKey(t.Id))
                .OrderBy(t => names[t.Id].Order).ThenBy(t => names[t.Id].Name, StringComparer.OrdinalIgnoreCase)
                .Select(t => new PracticeCatalogItemDto
                {
                    Id = t.Id,
                    Title = names[t.Id].Name,
                    Questions = t.Count,
                    // A syllabus picture is a file in the subject pictures.
                    Picture = string.IsNullOrWhiteSpace(names[t.Id].Picture) ? null
                        : fileService.Value.GetStaticFileUrl(new() { FileId = names[t.Id].Picture, ContainerType = ContainerType.SubjectPicture }),
                })];
        }

        private static async Task<PracticeProfileDto> BuildProfileAsync(IUnitOfWork uow, long userId, PracticePlayer? player)
        {
            player ??= new() { UserId = userId };
            var now = DateTimeOffset.UtcNow;
            var today = PracticeRules.Today(now, player.TimeZone);
            var from = today.AddDays(-6);
            var days = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.UserId == userId && t.Day >= from && t.Day <= today).ToListAsync();
            var todayRow = days.FirstOrDefault(t => t.Day == today);
            var level = PracticeRules.LevelOf(player.Xp);
            var hasEmail = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == userId).Select(t => t.Email != null && t.Email != string.Empty).FirstOrDefaultAsync();
            var board = player.BoardId is int boardId ? (await BoardNamesAsync(uow, [boardId], enabledOnly: false)).GetValueOrDefault(boardId)?.Name : null;
            var qualification = player.QualificationId is int qualificationId ? (await QualificationNamesAsync(uow, [qualificationId])).GetValueOrDefault(qualificationId)?.Name : null;
            var syllabus = player.SyllabusId is int syllabusId ? (await SyllabusNamesAsync(uow, [syllabusId])).GetValueOrDefault(syllabusId)?.Name : null;
            return new()
            {
                Xp = player.Xp,
                Level = level,
                LevelXp = PracticeRules.LevelStart(level),
                NextLevelXp = PracticeRules.LevelStart(level + 1),
                Streak = PracticeRules.CurrentStreak(player.Streak, player.LastGoalDay, player.Freezes, today),
                LongestStreak = player.LongestStreak,
                Freezes = player.Freezes,
                Today = todayRow is null ? new() { GoalSeconds = player.GoalMinutes * 60 } : Today(todayRow, player.GoalMinutes * 60),
                Week = [.. Enumerable.Range(0, 7).Select(from.AddDays).Select(d => days.FirstOrDefault(t => t.Day == d) is { } row
                    ? new PracticeWeekDayDto { Day = d, GoalMet = row.GoalMetAt is not null, Seconds = row.Seconds }
                    : new PracticeWeekDayDto { Day = d })],
                Answered = player.Answered,
                Correct = player.Correct,
                Rounds = player.Rounds,
                Badges = PracticeRules.BadgesFor(Stats(player)),
                Theme = player.Theme,
                GoalMinutes = player.GoalMinutes,
                Reminders = player.Reminders,
                HasEmail = hasEmail,
                TimeZone = player.TimeZone,
                Selection = player.BoardId is null && player.SyllabusId is null ? null : new()
                {
                    BoardId = player.BoardId,
                    BoardTitle = board,
                    QualificationId = player.QualificationId,
                    QualificationTitle = qualification,
                    SyllabusId = player.SyllabusId,
                    SyllabusTitle = syllabus,
                },
            };
        }

        /// <summary>
        /// The saved outcome of an answer already given in the round, for a request that arrives again. Nothing changes and
        /// nothing is earned twice: <c>Repeated</c> tells the client its XP was already counted.
        /// </summary>
        private async Task<ResultData<PracticeAnswerResultDto>> RepeatAnswerAsync(long roundId, long questionId, long userId, DateTimeOffset now)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var answer = await uow.GetRepository<PracticeAnswer>().GetManyQueryable(t => t.RoundId == roundId && t.QuestionId == questionId).FirstOrDefaultAsync();
            var question = await uow.GetRepository<ExamQuestion>().GetManyQueryable(t => t.Id == questionId).FirstOrDefaultAsync();
            var player = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.UserId == userId).FirstOrDefaultAsync();
            if (answer is null || question?.TrueAnswer is not byte trueAnswer || player is null)
            {
                return new(OperationResult.Duplicate) { Errors = [new() { Message = Localizer.Value["QuestionAlreadyAnswered"] },] };
            }

            var combo = await uow.GetRepository<PracticeRound>().GetManyQueryable(t => t.Id == roundId).Select(t => t.Combo).FirstOrDefaultAsync();
            var today = PracticeRules.Today(now, player.TimeZone);
            var day = await uow.GetRepository<PracticeDay>().GetManyQueryable(t => t.UserId == userId && t.Day == today).FirstOrDefaultAsync()
                ?? new PracticeDay { UserId = userId, Day = today };
            return new(OperationResult.Succeeded)
            {
                Data = new()
                {
                    IsCorrect = answer.IsCorrect,
                    CorrectChoice = trueAnswer,
                    Explanation = string.IsNullOrWhiteSpace(question.AnswerFull) ? null : question.AnswerFull,
                    ExplanationImage = ImageUrl(question.AnswerFullFile),
                    Xp = answer.Xp,
                    Combo = combo,
                    Repeated = true,
                    TotalXp = player.Xp,
                    Level = PracticeRules.LevelOf(player.Xp),
                    Today = Today(day, player.GoalMinutes * 60),
                    Streak = PracticeRules.CurrentStreak(player.Streak, player.LastGoalDay, player.Freezes, today),
                },
            };
        }

        private static PracticeTodayDto Today(PracticeDay day, int goalSeconds) => new()
        {
            Seconds = day.Seconds,
            GoalSeconds = goalSeconds,
            GoalMet = day.GoalMetAt is not null,
            Answered = day.Answered,
            Correct = day.Correct,
            Xp = day.Xp,
        };

        private static PracticeRules.PlayerStats Stats(PracticePlayer player) =>
            new(player.Rounds, player.PerfectRounds, player.Correct, player.BestCombo, player.LongestStreak, PracticeRules.LevelOf(player.Xp));

        /// <summary>Syllabus names ("Accounting (0985)") by id, for questions and stats.</summary>
        private static async Task<Dictionary<int, string?>> TitlesAsync(IUnitOfWork uow, IEnumerable<int?> ids) =>
            (await SyllabusNamesAsync(uow, [.. ids.OfType<int>()])).ToDictionary(t => t.Key, t => t.Value.Name);

        private static async Task<Dictionary<int, CatalogName>> BoardNamesAsync(IUnitOfWork uow, IReadOnlyCollection<int> ids, bool enabledOnly)
        {
            List<int> list = [.. ids.Distinct()];
            return list.Count == 0 ? [] : await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => list.Contains(t.Id) && (!enabledOnly || t.IsEnabled))
                .ToDictionaryAsync(t => t.Id, t => new CatalogName(t.ShortName ?? t.Name, t.ListOrder, t.Logo));
        }

        private static async Task<Dictionary<int, CatalogName>> QualificationNamesAsync(IUnitOfWork uow, IReadOnlyCollection<int> ids)
        {
            List<int> list = [.. ids.Distinct()];
            return list.Count == 0 ? [] : await uow.GetRepository<CurriculumQualification, int>().GetManyQueryable(t => list.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => new CatalogName(t.Name, t.ListOrder, null));
        }

        private static async Task<Dictionary<int, CatalogName>> SyllabusNamesAsync(IUnitOfWork uow, IReadOnlyCollection<int> ids)
        {
            List<int> list = [.. ids.Distinct()];
            if (list.Count == 0)
            {
                return [];
            }

            var rows = await uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable(t => list.Contains(t.Id))
                .Select(t => new { t.Id, t.Name, t.Code, t.ListOrder, t.Picture }).ToListAsync();
            return rows.ToDictionary(t => t.Id, t => new CatalogName(SyllabusName(t.Name, t.Code), t.ListOrder, t.Picture));
        }

        /// <summary>"Accounting (0985)": the code added unless the name already holds it.</summary>
        internal static string? SyllabusName(string? name, string? code) =>
            string.IsNullOrWhiteSpace(code) || (name?.Contains(code, StringComparison.OrdinalIgnoreCase) ?? false) ? name : $"{name} ({code.Trim()})";

        private sealed record CatalogName(string? Name, int Order, string? Picture);

        /// <summary>The player's row, tracked by <paramref name="uow"/>; made (and saved) on first use. Two first requests at
        /// the same moment: the unique index fails the second, which the client simply sends again.</summary>
        private static async Task<PracticePlayer> GetOrCreatePlayerAsync(IUnitOfWork uow, long userId, DateTimeOffset now)
        {
            var repository = uow.GetRepository<PracticePlayer>();
            var player = await repository.GetManyQueryable(t => t.UserId == userId, tracking: true).FirstOrDefaultAsync();
            if (player is not null)
            {
                return player;
            }

            player = new() { UserId = userId, CreationDate = now };
            repository.Add(player);
            _ = await uow.SaveChangesAsync();
            return player;
        }

        private static List<long> RoundQuestionIds(PracticeRound round) =>
            [.. round.QuestionIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => long.Parse(t, CultureInfo.InvariantCulture))];

        private ResultData<T> NotValid<T>(string message) => new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value[message] },] };
    }
}
