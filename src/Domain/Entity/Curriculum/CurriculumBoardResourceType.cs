namespace GamaEdtech.Domain.Entity.Curriculum
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A resource type a board offers (Worksheets for Cambridge and Edexcel, Student Books for Edexcel only): the board's
    /// classification list on the website. Taken from the old lookup list's parents when the lists moved onto the curriculum.
    /// </summary>
    [Table(nameof(CurriculumBoardResourceType))]
    public class CurriculumBoardResourceType : IEntity<CurriculumBoardResourceType, int>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Int)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public int Id { get; set; }

        [Column(nameof(BoardId), DataType.Int)]
        [Required]
        public int BoardId { get; set; }

        [Column(nameof(ResourceTypeId), DataType.Int)]
        [Required]
        public int ResourceTypeId { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<CurriculumBoardResourceType> builder)
        {
            _ = builder.HasIndex(t => new { t.BoardId, t.ResourceTypeId }).IsUnique(true);
            _ = builder.HasOne<CurriculumBoard>().WithMany().HasForeignKey(t => t.BoardId).OnDelete(DeleteBehavior.Cascade);
            _ = builder.HasOne<CurriculumResourceType>().WithMany().HasForeignKey(t => t.ResourceTypeId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
