namespace GamaEdtech.Infrastructure.Interface
{
    using System.Diagnostics.CodeAnalysis;
    using System.Text.Json.Nodes;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.ExamImport;
    using GamaEdtech.Data.Dto.Taxonomy;

    /// <summary>
    /// The lookup lists (boards, grades, subjects, topics, paper types), from this backend's tables. Answers keep the
    /// shape gama-api once sent, which the front still reads.
    /// </summary>
    [Injectable]
    public interface ITaxonomySource
    {
        /// <summary>Every board, as its gama-api id and title.</summary>
        Task<ResultData<IEnumerable<KeyValuePair<int, string?>>>> GetBoardsAsync();

        /// <summary>The options of one kind (board, grade, course, subject, topic, paper, classification) under a parent.</summary>
        Task<ResultData<IEnumerable<ExamImportOptionDto>>> GetExamOptionsAsync([NotNull] ExamImportOptionsRequestDto requestDto);

        /// <summary>One of gama-api's lookup lists (<c>types/list</c>), anonymously, with all its fields.</summary>
        Task<ResultData<IReadOnlyList<TaxonomyItemDto>>> GetTypeItemsAsync([NotNull] TaxonomyListRequestDto requestDto);

        /// <summary>gama-api's <c>types/list</c> for the website, anonymously, with <paramref name="query"/> as its query string
        /// (<c>type</c>, <c>section_id</c>, <c>base_id</c>, <c>course_id</c>, <c>lesson_id</c>, <c>is_paper</c>, <c>is_school</c>),
        /// and its <c>data</c> (the items) as gama-api sends it.</summary>
        Task<ResultData<JsonArray>> GetTypeListAsync([NotNull] string query);
    }
}
