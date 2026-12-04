namespace GamaEdtech.Domain.Entity.Curriculum
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A past paper, tutorial or exam that a topic's linked list brings in from another board: the content, the topic whose
    /// list shows it (and that topic's board), the GAMA topic the link goes through, and where it comes from. Derived from
    /// the exact topic links and the content's topics (<c>CurriculumPlacementSync</c>), kept current on every save that
    /// changes either, and checked by a daily job; never written by hand. Lists read it with one indexed lookup instead of
    /// working the links out on every request. A board's own content is not stored here: lists find it on the content's own
    /// keys. See docs/business/curriculum.md, "Linked lists".
    /// </summary>
    [Table(nameof(CurriculumContentPlacement))]
    public class CurriculumContentPlacement : IEntity<CurriculumContentPlacement, long>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(ContentKind), DataType.Byte)]
        [Required]
        public CurriculumContentKind ContentKind { get; set; } = CurriculumContentKind.PastPaper;

        [Column(nameof(ContentId), DataType.Long)]
        [Required]
        public long ContentId { get; set; }

        /// <summary>The topic whose list shows the content.</summary>
        [Column(nameof(ViewTopicId), DataType.Int)]
        [Required]
        public int ViewTopicId { get; set; }

        /// <summary>The board of <see cref="ViewTopicId"/>, so a whole board's list needs no join.</summary>
        [Column(nameof(ViewBoardId), DataType.Int)]
        [Required]
        public int ViewBoardId { get; set; }

        /// <summary>The GAMA topic the link goes through; a change to its links rebuilds its rows.</summary>
        [Column(nameof(MasterTopicId), DataType.Int)]
        [Required]
        public int MasterTopicId { get; set; }

        [Column(nameof(Source), DataType.Byte)]
        [Required]
        public CurriculumPlacementSource Source { get; set; } = CurriculumPlacementSource.Master;

        /// <summary>The board of the topic the content is tagged with (GAMA for <see cref="CurriculumPlacementSource.Master"/>),
        /// for the order of the other boards' groups.</summary>
        [Column(nameof(SourceBoardId), DataType.Int)]
        [Required]
        public int SourceBoardId { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<CurriculumContentPlacement> builder)
        {
            // No foreign keys: the rows follow the links and topics in a later save of the same SaveChanges, so a topic or link
            // removed in the first save must not be blocked by them.
            _ = builder.OwnEnumeration<CurriculumContentPlacement, CurriculumContentKind, byte>(t => t.ContentKind);
            _ = builder.OwnEnumeration<CurriculumContentPlacement, CurriculumPlacementSource, byte>(t => t.Source);
            string[] covered = [nameof(ContentId), nameof(Source), nameof(SourceBoardId)];
            _ = builder.HasIndex(t => new { t.ContentKind, t.ViewBoardId }).HasAnnotation("SqlServer:Include", covered);
            _ = builder.HasIndex(t => new { t.ContentKind, t.ViewTopicId }).HasAnnotation("SqlServer:Include", covered);
            _ = builder.HasIndex(t => new { t.ContentKind, t.ContentId });
            _ = builder.HasIndex(t => t.MasterTopicId);
        }
    }
}
