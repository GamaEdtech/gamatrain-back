namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Linq;
    using System.Text.Json.Nodes;

    /// <summary>
    /// A school page's study resources: for each board the school follows, a few exams, tutorials, study materials and past
    /// papers of that board, with a link to the board's search list. Each tab is that search list itself (the same query the
    /// "See all" page runs), so its total and items are what the link shows: own and linked-in content, public statuses only.
    /// A tab with fewer than <see cref="MinItems"/> items isn't shown, so a page never links a near-empty list. Each school
    /// gets its own stable pick from the list's first rows (seeded by its id), so schools on the same board link to different
    /// items. See docs/business/schools-directory.md, "Study resources".
    /// </summary>
    internal static class SchoolStudyResources
    {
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

        /// <summary>The search list's first rows a school's pick is drawn from (the searches' largest page).</summary>
        public const int PoolSize = 50;

        /// <summary>The search query of a board's tab: the "See all" page's own (board by its old id, papers or study materials
        /// by <c>is_paper</c>), first page of <see cref="PoolSize"/>.</summary>
        public static string SearchQuery(string tab, int boardCode)
        {
            var query = string.Create(CultureInfo.InvariantCulture, $"section={boardCode}&page=1&perpage={PoolSize}");
            return tab switch
            {
                PaperTab => query + "&is_paper=true",
                StudyMaterialsTab => query + "&is_paper=false",
                ExamTab or TutorialTab => query,
                _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, null),
            };
        }

        /// <summary>A school's <paramref name="take"/> rows of a pool (rows with an <c>id</c>): the same every time for the same
        /// school and pool, and spread over the pool across schools.</summary>
        public static List<JsonNode> Pick(IEnumerable<JsonNode?> pool, long schoolId, int take = Shown)
            => [.. pool.OfType<JsonNode>().Select(t => (Row: t, Id: IdOf(t))).Where(t => t.Id is not null)
                .DistinctBy(t => t.Id).OrderBy(t => Mix(t.Id!.Value, schoolId)).ThenBy(t => t.Id).Take(take).Select(t => t.Row)];

        // A row's id, as the searches write it (a number or a string of one).
        private static long? IdOf(JsonNode row)
            => row["id"] is JsonValue value && long.TryParse(value.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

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
