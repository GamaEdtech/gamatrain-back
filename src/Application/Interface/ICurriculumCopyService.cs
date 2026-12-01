namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Curriculum;

    /// <summary>
    /// The copy that first filled the <c>Curriculum*</c> tables from the lookup lists (<c>LegacyTaxonomyItems</c>,
    /// <c>LegacyTaxonomyRelations</c>) and the school boards, and what it left behind: each copied list against its source,
    /// and the rows it could not place (the review list). The curriculum is edited here now, so nothing runs the copy any
    /// more (no job, no admin button since 2026-12-01: it would overwrite those edits); only the tests use it to fill the
    /// model from their fixtures. It goes with the lookup lists. See docs/business/curriculum.md, "The copy".
    /// </summary>
    [Injectable]
    public interface ICurriculumCopyService
    {
        Task<ResultData<CurriculumCopyResultDto>> CopyAsync();

        /// <summary>Each copied list against its source, and how much of the content finds its place in the model.</summary>
        Task<ResultData<CurriculumCheckDto>> CheckAsync();

        Task<ResultData<IReadOnlyList<CurriculumCopyIssueDto>>> GetIssuesAsync(string? kind);
    }
}
