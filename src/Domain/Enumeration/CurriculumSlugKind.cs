namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>What an earlier slug in <c>CurriculumSlugHistory</c> belonged to. Stored: never renumber.</summary>
    public sealed class CurriculumSlugKind : Enumeration<CurriculumSlugKind, byte>
    {
        [Display]
        public static readonly CurriculumSlugKind Board = new(nameof(Board), 1);

        /// <summary>A qualification (<c>CurriculumQualifications</c>), a "level" in the website's URLs.</summary>
        [Display]
        public static readonly CurriculumSlugKind Level = new(nameof(Level), 2);

        /// <summary>A syllabus (<c>CurriculumSyllabus</c>), a "subject" in the website's URLs.</summary>
        [Display]
        public static readonly CurriculumSlugKind Subject = new(nameof(Subject), 3);

        public CurriculumSlugKind()
        {
        }

        public CurriculumSlugKind(string name, byte value)
            : base(name, value)
        {
        }
    }
}
