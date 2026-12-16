namespace GamaEdtech.Application.Service
{
    using System.Linq;

    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Domain.Specification.Exam;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// A school page's study resources: for each board the school follows, a few published papers, study materials, exams
    /// and tutorials of that board, with a link to the board's search list. A tab with fewer than <see cref="MinItems"/>
    /// items isn't shown, so a page never links a near-empty list. Each school gets its own stable pick from the board's
    /// newest items (seeded by its id), so schools on the same board link to different items. See
    /// docs/business/schools-directory.md, "Study resources".
    /// </summary>
    internal static class SchoolStudyResources
    {
        private static readonly byte[] PublishedExamStatuses = [.. PublishedExamSpecification.Statuses];

        // The tabs, by the search page's type names (/search/{type}/{board}).
        public const string PaperTab = "paper";
        public const string StudyMaterialsTab = "study-materials";
        public const string ExamTab = "exam";
        public const string TutorialTab = "tutorial";

        /// <summary>The tabs in their order on the page: exams first (the one a page opens on), then tutorials, study
        /// materials and past papers.</summary>
        public static readonly string[] Tabs = [ExamTab, TutorialTab, StudyMaterialsTab, PaperTab];

        /// <summary>The fewest items a tab needs to be shown.</summary>
        public const int MinItems = 5;

        /// <summary>The items a tab lists.</summary>
        public const int Shown = 5;

        /// <summary>The board's newest items a school's pick is drawn from.</summary>
        public const int PoolSize = 60;

        /// <summary>A board's tab: how many published items it has, and the ids of its newest <see cref="PoolSize"/>.</summary>
        public static async Task<(int Total, List<long> Pool)> PoolAsync(IUnitOfWork uow, int boardId, string tab)
        {
            var query = tab switch
            {
                PaperTab or StudyMaterialsTab => uow.GetRepository<PastPaper>()
                    .GetManyQueryable(t => t.CurriculumBoardId == boardId && t.Status == PastPaperStatus.Confirmed && !t.IsDeleted && t.IsPaper == (tab == PaperTab))
                    .Select(t => t.Id),
                // The statuses every public exam list shows, so the tab's total is the board's exam search total.
                ExamTab => uow.GetRepository<Exam>()
                    .GetManyQueryable(t => t.CurriculumBoardId == boardId && !t.IsDeleted && PublishedExamStatuses.Contains(t.Status))
                    .Select(t => t.Id),
                TutorialTab => uow.GetRepository<Tutorial>()
                    .GetManyQueryable(t => t.CurriculumBoardId == boardId && t.Status == TutorialStatus.Confirmed)
                    .Select(t => t.Id),
                _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, null),
            };

            var total = await query.CountAsync();
            return total < MinItems ? (total, []) : (total, await query.OrderByDescending(t => t).Take(PoolSize).ToListAsync());
        }

        /// <summary>A school's <paramref name="take"/> items of a pool: the same every time for the same school and pool, and
        /// spread over the pool across schools.</summary>
        public static List<long> Pick(IEnumerable<long> pool, long schoolId, int take = Shown)
            => [.. pool.Distinct().OrderBy(t => Mix(t, schoolId)).ThenBy(t => t).Take(take)];

        // splitmix64's finalizer over the item and school ids: a fixed, well-spread order per school.
        private static ulong Mix(long id, long schoolId)
        {
            unchecked
            {
                var z = (ulong)id ^ ((ulong)schoolId * 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
    }
}
