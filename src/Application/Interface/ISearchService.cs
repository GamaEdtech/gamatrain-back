namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;
    using System.Text.Json.Nodes;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;

    using Microsoft.Extensions.Primitives;

    [Injectable]
    public interface ISearchService
    {
        /// <summary>gama-api's public search (or its per-type counts with <paramref name="typesStats"/>) for the site's search
        /// page, cached for everyone: it is the same for every visitor.</summary>
        Task<ResultData<JsonObject>> SearchAsync([NotNull] IEnumerable<KeyValuePair<string, StringValues>> query, bool typesStats);

        /// <summary>gama-api's public paper list (<c>tests/search</c>) for the subject directory, cached for everyone the
        /// same way. Unlike a paper's own page (<c>tests/{id}</c>), fetching it counts no views, so caching it is safe.</summary>
        Task<ResultData<JsonObject>> SearchPapersAsync([NotNull] IEnumerable<KeyValuePair<string, StringValues>> query);

        /// <summary>gama-api's public data of one past paper (<c>tests/{id}</c>) for its page, fetched anonymously and cached for
        /// everyone. Fetched anonymously, so it holds nothing per user.</summary>
        Task<ResultData<JsonObject>> GetPaperAsync(long id);

        /// <summary>gama-api's <c>tutorials/{id}</c>: a published tutorial's page, cached for everyone (it holds nothing per user).</summary>
        /// <summary>A question's public page by its code (or id), cached like a paper's page; <paramref name="full"/> adds the topic's tutorial.</summary>
        Task<ResultData<JsonObject>> GetExamTestPageAsync([NotNull] string identity, bool full);

        /// <summary>A random published question of a subject (<c>lesson</c>) and topic for practice; never cached.</summary>
        Task<ResultData<JsonObject>> GetRandomExamTestAsync([NotNull] IEnumerable<KeyValuePair<string, StringValues>> query);

        Task<ResultData<JsonObject>> GetTutorialAsync(long id);

        /// <summary>gama-api's <c>tutorials/lessonTree/{subject}</c>: the subject's seasons and chapters with their tutorials,
        /// routed and cached like <see cref="GetTutorialAsync"/>.</summary>
        Task<ResultData<JsonObject>> GetLessonTreeAsync(long subjectId);

        /// <summary>gama-api's <c>types/list</c> (boards, grades, subjects, topics, classifications, papers, extra file types,
        /// variants), cached for everyone.
        /// Another list name is refused.</summary>
        Task<ResultData<JsonArray>> GetTypesAsync([NotNull] IEnumerable<KeyValuePair<string, StringValues>> query);

        /// <summary>The home page's counts for a board (<paramref name="section"/>) and grade (<paramref name="grade"/>) in one answer:
        /// gama-api's papers, study materials, exams and tutorials, plus this app's public teacher profiles and schools. A count that
        /// couldn't be fetched is left out, and the result is then marked failed so it isn't cached.</summary>
        Task<ResultData<JsonObject>> GetHomeStatsAsync(string? section, string? grade);

        /// <summary>gama-api's <c>recommendations/related</c> (content related to an item, for a page's "related" rows), cached.
        /// On a paper's page its related papers follow the past papers' route.</summary>
        Task<ResultData<JsonObject>> GetRelatedAsync([NotNull] IEnumerable<KeyValuePair<string, StringValues>> query);

        /// <summary>A school page's study resources, cached: for each board the school follows (in the boards' order, by its old
        /// id <c>code</c>), the tabs <c>exam</c>, <c>tutorial</c>, <c>study-materials</c>, <c>paper</c> (in that order) whose
        /// board search list has at least 5 items, each with that list's total and this school's pick of 5 of its rows. Empty
        /// for an unknown school.</summary>
        Task<ResultData<JsonObject>> GetSchoolResourcesAsync(long schoolId);
    }
}
