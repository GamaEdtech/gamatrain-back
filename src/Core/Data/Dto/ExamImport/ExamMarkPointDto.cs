namespace GamaEdtech.Data.Dto.ExamImport
{
    /// <summary>One mark point of a written question's mark scheme: what earns the marks, and how many.</summary>
    public sealed class ExamMarkPointDto
    {
        public required string Text { get; set; }

        public int Marks { get; set; }
    }
}
