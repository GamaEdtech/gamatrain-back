namespace GamaEdtech.Infrastructure.Interface
{
    using System.Diagnostics.CodeAnalysis;
    using System.Text.Json.Nodes;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>
    /// The tutorials, from this backend's tables. Every call is anonymous and answers in the shape gama-api once sent. See
    /// docs/business/tutorials.md.
    /// </summary>
    [Injectable]
    public interface ITutorialSource
    {
        /// <summary>gama-api's <c>tutorials/{id}</c>: a published tutorial's page. Each fetch counts a view.</summary>
        Task<ResultData<JsonObject>> GetTutorialAsync(long id);

        /// <summary>gama-api's <c>tutorials/lessonTree/{subject}</c>: the subject's seasons and chapters, each with its
        /// published tutorials.</summary>
        Task<ResultData<JsonObject>> GetLessonTreeAsync(long subjectId);

        /// <summary>gama-api's <c>search?type=tutorial</c> with <paramref name="query"/> as its query string: <c>num</c> and
        /// <c>list</c> of published tutorials only (the search service builds the counts).</summary>
        Task<ResultData<JsonObject>> SearchTutorialsAsync([NotNull] string query);

        /// <summary>The tutorials related to a page's item (<paramref name="source"/> <c>test</c>, <c>exam</c> or
        /// <c>tutorial</c>), for its "Related Tutorials" row: gama-api's <c>recommendations/related</c> <c>tutorials</c>.</summary>
        Task<ResultData<JsonArray>> GetRelatedTutorialsAsync([NotNull] string source, long id);

        /// <summary>The published tutorials among <paramref name="ids"/>, in their order, as related rows (a school page's
        /// study resources).</summary>
        Task<ResultData<JsonArray>> GetTutorialRowsAsync([NotNull] IReadOnlyList<long> ids);
    }
}
