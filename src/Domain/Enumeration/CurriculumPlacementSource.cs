namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>How a linked list reaches content of another board (<c>CurriculumContentPlacements</c>, see
    /// docs/business/curriculum.md, "Linked lists"). The board's own content is not stored there. Stored: never renumber.</summary>
    public sealed class CurriculumPlacementSource : Enumeration<CurriculumPlacementSource, byte>
    {
        /// <summary>Tagged with the GAMA topic the list's topic is exactly linked to.</summary>
        [Display]
        public static readonly CurriculumPlacementSource Master = new(nameof(Master), 1);

        /// <summary>Tagged with another board's topic exactly linked to the same GAMA topic (or, in GAMA's list, to that
        /// GAMA topic).</summary>
        [Display]
        public static readonly CurriculumPlacementSource OtherBoard = new(nameof(OtherBoard), 2);

        public CurriculumPlacementSource()
        {
        }

        public CurriculumPlacementSource(string name, byte value)
            : base(name, value)
        {
        }
    }
}
