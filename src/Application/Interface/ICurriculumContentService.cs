namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Curriculum;

    /// <summary>
    /// The curriculum's status for the admin panel. Content's curriculum keys are written on every save
    /// (<c>CurriculumKeys</c>, since 2026-12-02; before, the <c>LinkCurriculumContent</c> job placed it every 15 minutes).
    /// See docs/business/curriculum.md, "Content keys".
    /// </summary>
    [Injectable]
    public interface ICurriculumContentService
    {
        /// <summary>Which of the curriculum's routes are Native, for the website (reads) and the admin (writes).</summary>
        CurriculumStatusDto GetStatus();
    }
}
