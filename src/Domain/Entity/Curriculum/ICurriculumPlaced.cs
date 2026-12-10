namespace GamaEdtech.Domain.Entity.Curriculum
{
    /// <summary>Content placed in the curriculum by its own keys (past papers, tutorials, exams, exam questions), so one place
    /// filter serves them all (<c>CurriculumLinking.InPlace</c>).</summary>
    public interface ICurriculumPlaced
    {
        int? CurriculumBoardId { get; }

        int? CurriculumQualificationId { get; }

        int? CurriculumSyllabusId { get; }
    }
}
