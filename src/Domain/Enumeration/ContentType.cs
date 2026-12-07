namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    public sealed class ContentType : Enumeration<ContentType, byte>
    {
        [Display]
        public static readonly ContentType PastPaper = new(nameof(PastPaper), 1);

        [Display]
        public static readonly ContentType Test = new(nameof(Test), 2);

        [Display]
        public static readonly ContentType Multimedia = new(nameof(Multimedia), 3);

        [Display]
        public static readonly ContentType Exam = new(nameof(Exam), 4);

        [Display]
        public static readonly ContentType ExamAnalysis = new(nameof(ExamAnalysis), 5);

        /// <summary>A premium theme of the practice game, bought once (<c>practice/themes/{code}/purchase</c>).</summary>
        [Display]
        public static readonly ContentType PracticeTheme = new(nameof(PracticeTheme), 6);

        public ContentType()
        {
        }

        public ContentType(string name, byte value)
            : base(name, value)
        {
        }
    }
}
