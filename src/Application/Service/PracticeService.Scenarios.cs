namespace GamaEdtech.Application.Service
{
    using System;
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Scenarios: a question told as a mission. Written by people or by the AI writer (which saves them for review), played
    /// only once confirmed, and never needed: a question without one plays as answer blocks. See
    /// docs/business/practice-game.md, "Scenarios".
    /// </summary>
    public sealed partial class PracticeService
    {
        private const int MaxScenarioPage = 100;
        private const int MaxFeedbackLength = 500;
        private const int CandidateChunk = 500;
        private const int MaxCandidateScan = 30_000;

        public async Task<ResultData<PracticeScenarioListDto>> GetScenariosAsync(Status? status, int? syllabusId, bool feedback, int page, int size)
        {
            try
            {
                size = Math.Clamp(size, 1, MaxScenarioPage);
                page = Math.Max(page, 1);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var query = from scenario in uow.GetRepository<PracticeScenario>().GetManyQueryable()
                            join question in uow.GetRepository<ExamQuestion>().GetManyQueryable() on scenario.QuestionId equals question.Id
                            select new { scenario, question };
                if (status is not null)
                {
                    query = query.Where(t => t.scenario.Status == status);
                }

                if (syllabusId is int subject)
                {
                    query = query.Where(t => t.question.CurriculumSyllabusId == subject);
                }

                if (feedback)
                {
                    query = query.Where(t => t.scenario.Feedback != null);
                }

                var total = await query.CountAsync();
                var ordered = feedback
                    ? query.OrderByDescending(t => t.scenario.FeedbackPriority).ThenBy(t => t.scenario.FeedbackDate).ThenBy(t => t.scenario.Id)
                    : query.OrderByDescending(t => t.scenario.CreationDate).ThenByDescending(t => t.scenario.Id);
                var rows = await ordered.Skip((page - 1) * size).Take(size).ToListAsync();
                var titles = await TitlesAsync(uow, rows.Select(t => t.question.CurriculumSyllabusId));
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Total = total,
                        Items = [.. rows.Select(t => new PracticeScenarioAdminDto
                        {
                            QuestionId = t.question.Id,
                            QuestionText = ExamQuestionText.SplitTitle(t.question.Question).Question,
                            Options = [t.question.AnswerA, t.question.AnswerB, t.question.AnswerC, t.question.AnswerD],
                            SyllabusTitle = t.question.CurriculumSyllabusId is int s ? titles.GetValueOrDefault(s) : null,
                            Status = t.scenario.Status.Name,
                            Mission = t.scenario.Mission,
                            Target = t.scenario.Target,
                            Item = t.scenario.Item,
                            Success = t.scenario.Success,
                            Feedback = t.scenario.Feedback,
                            FeedbackPriority = t.scenario.FeedbackPriority?.Name,
                            FeedbackDate = t.scenario.FeedbackDate,
                            CreationDate = t.scenario.CreationDate,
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

        public async Task<ResultData<IReadOnlyList<PracticeScenarioCandidateDto>>> GetScenarioCandidatesAsync(int? syllabusId, long? afterId, int take)
        {
            try
            {
                take = Math.Clamp(take, 1, MaxScenarioPage);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                if (await GamaBoardIdAsync(uow) is not int boardId)
                {
                    return new(OperationResult.Succeeded) { Data = [] };
                }

                var scenarios = uow.GetRepository<PracticeScenario>().GetManyQueryable().Select(t => t.QuestionId);
                var query = Playable(uow).Where(t => t.CurriculumBoardId == boardId && !scenarios.Contains(t.Id));
                if (syllabusId is int subject)
                {
                    query = query.Where(t => t.CurriculumSyllabusId == subject);
                }

                // A boss question plays as a card whatever it has, so it never needs a scenario. The rule is in code, so rows are
                // read in chunks until enough are found: in a formula-heavy subject nearly every question is a boss, and reading
                // a fixed few rows answered an empty page while questions further on could still get a scenario. afterId is a
                // cursor, for a writer that skips questions (they never get a scenario, so without it they'd fill every page).
                var picked = new List<ExamQuestion>();
                var from = afterId ?? 0;
                for (var scanned = 0; picked.Count < take && scanned < MaxCandidateScan;)
                {
                    var after = from;
                    var chunk = await query.Where(t => t.Id > after).OrderBy(t => t.Id).Take(CandidateChunk).ToListAsync();
                    if (chunk.Count == 0)
                    {
                        break;
                    }

                    picked.AddRange(chunk.Where(t => !IsBoss(t)).Take(take - picked.Count));
                    from = chunk[^1].Id;
                    scanned += chunk.Count;
                }
                var titles = await TitlesAsync(uow, picked.Select(t => t.CurriculumSyllabusId));
                return new(OperationResult.Succeeded)
                {
                    Data = [.. picked.Select(t => new PracticeScenarioCandidateDto
                    {
                        QuestionId = t.Id,
                        Text = PracticeRules.PlainText(ExamQuestionText.SplitTitle(t.Question).Question),
                        Options = [.. new[] { t.AnswerA, t.AnswerB, t.AnswerC, t.AnswerD }.Select(o => PracticeRules.PlainText(o))],
                        SyllabusTitle = t.CurriculumSyllabusId is int s ? titles.GetValueOrDefault(s) : null,
                    })],
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> SaveScenarioAsync([NotNull] PracticeScenarioSaveRequestDto requestDto)
        {
            try
            {
                if (PracticeRules.ScenarioError(requestDto.Mission, requestDto.Target, requestDto.Item, requestDto.Success) is { } error)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value[error] },] };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                if (!await Playable(uow).AnyAsync(t => t.Id == requestDto.QuestionId))
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["PracticeQuestionNotFound"] },] };
                }

                var now = DateTimeOffset.UtcNow;
                var repository = uow.GetRepository<PracticeScenario>();
                var scenario = await repository.GetManyQueryable(t => t.QuestionId == requestDto.QuestionId).FirstOrDefaultAsync();
                var isNew = scenario is null;
                if (scenario is null)
                {
                    scenario = new PracticeScenario { QuestionId = requestDto.QuestionId, CreationUserId = requestDto.UserId, CreationDate = now };
                    repository.Add(scenario);
                }

                scenario.Mission = requestDto.Mission!.Trim();
                scenario.Target = requestDto.Target!;
                scenario.Item = requestDto.Item!;
                scenario.Success = string.IsNullOrWhiteSpace(requestDto.Success) ? null : requestDto.Success.Trim();

                // A rewrite answers the reviewer's comment, and plays at once unless the writer asks for review.
                scenario.Feedback = null;
                scenario.FeedbackPriority = null;
                scenario.FeedbackUserId = null;
                scenario.FeedbackDate = null;
                scenario.Status = requestDto.Confirm ? Status.Confirmed : Status.Review;
                scenario.ReviewUserId = requestDto.Confirm ? requestDto.UserId : null;
                scenario.ReviewDate = requestDto.Confirm ? now : null;
                if (!isNew)
                {
                    // Read untracked: mark the rewrite as changed, or it is never saved.
                    _ = repository.Update(scenario);
                }

                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> ReviewScenarioAsync(long questionId, bool approve, long userId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<PracticeScenario>();
                var scenario = await repository.GetManyQueryable(t => t.QuestionId == questionId).FirstOrDefaultAsync();
                if (scenario is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["PracticeScenarioNotFound"] },] };
                }

                scenario.Status = approve ? Status.Confirmed : Status.Rejected;
                scenario.ReviewUserId = userId;
                scenario.ReviewDate = DateTimeOffset.UtcNow;
                _ = repository.Update(scenario);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> CommentScenarioAsync(long questionId, string? comment, [NotNull] PracticeScenarioPriority priority, long userId)
        {
            try
            {
                comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
                if (comment?.Length > MaxFeedbackLength)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["PracticeScenarioFeedbackTooLong"] },] };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<PracticeScenario>();
                var scenario = await repository.GetManyQueryable(t => t.QuestionId == questionId).FirstOrDefaultAsync();
                if (scenario is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["PracticeScenarioNotFound"] },] };
                }

                // The status is left alone: a commented scenario keeps playing until it is rewritten or rejected.
                scenario.Feedback = comment;
                scenario.FeedbackPriority = comment is null ? null : priority;
                scenario.FeedbackUserId = comment is null ? null : userId;
                scenario.FeedbackDate = comment is null ? null : DateTimeOffset.UtcNow;
                _ = repository.Update(scenario);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> DeleteScenarioAsync(long questionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var deleted = await uow.GetRepository<PracticeScenario>().GetManyQueryable(t => t.QuestionId == questionId).ExecuteDeleteAsync();
                return deleted == 0
                    ? new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["PracticeScenarioNotFound"] },] }
                    : new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        /// <summary>The confirmed scenarios of a round's questions.</summary>
        private static async Task<Dictionary<long, PracticeScenarioDto>> ConfirmedScenariosAsync(IUnitOfWork uow, IReadOnlyCollection<long> questionIds)
            => await uow.GetRepository<PracticeScenario>().GetManyQueryable(t => questionIds.Contains(t.QuestionId) && t.Status == Status.Confirmed)
                .ToDictionaryAsync(t => t.QuestionId, t => new PracticeScenarioDto { Mission = t.Mission, Target = t.Target, Item = t.Item, Success = t.Success });
    }
}
