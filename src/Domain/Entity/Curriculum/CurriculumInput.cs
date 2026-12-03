namespace GamaEdtech.Domain.Entity.Curriculum
{
    /// <summary>
    /// Where a save puts content, as the API gives it: the old lookup ids (a board, grade, subject, and a paper's paper type
    /// and variant or an exam's exam type). Not stored: the database context turns it into the content's curriculum keys on
    /// save (<c>CurriculumKeys</c>). A save gives the whole place; a field it doesn't give is cleared. See
    /// docs/business/curriculum.md, "The write switch".
    /// </summary>
    public sealed record CurriculumPlaceInput(int? Board, int? Grade, int? Subject, int? PaperType = null, int? Variant = null, int? ExamType = null);

    /// <summary>A content's topics as the API gives them: old topic ids joined by "+", in order (null or empty: none). Not
    /// stored: the save writes them as <c>CurriculumContentTopics</c>.</summary>
    public sealed record CurriculumTopicsInput(string? Ids);

    /// <summary>An extra file's type as the API gives it (an old id; null: none). Not stored: the save writes the file's
    /// curriculum document type.</summary>
    public sealed record CurriculumFileTypeInput(int? Type);
}
