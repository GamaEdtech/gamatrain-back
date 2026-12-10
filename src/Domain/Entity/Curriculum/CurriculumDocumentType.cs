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
    /// A kind of file a paper comes with: question paper, mark scheme, examiner report, insert, audio, confidential
    /// instructions. Replaces the website's labels by type id (IN, SF, CI, PM...).
    /// </summary>
    [Table(nameof(CurriculumDocumentType))]
    public class CurriculumDocumentType : IEntity<CurriculumDocumentType, int>, IContentLocalizeable
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Int)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public int Id { get; set; }

        /// <summary>Its old id (an extra file type's, or a fresh one from the <c>CurriculumLegacyIds</c> sequence), or null for the question paper, its Word file and the mark scheme, which are a paper's own files.</summary>
        [Column(nameof(LegacyId), DataType.Int)]
        public int? LegacyId { get; set; }

        /// <summary>In file names and codes (qp, ms, in, sf).</summary>
        [Column(nameof(Code), DataType.String)]
        [StringLength(20)]
        [Required]
        public string? Code { get; set; }

        [Column(nameof(Name), DataType.UnicodeString)]
        [StringLength(100)]
        [Required]
        public string? Name { get; set; }

        [Column(nameof(ShortLabel), DataType.UnicodeString)]
        [StringLength(20)]
        public string? ShortLabel { get; set; }

        /// <summary>A full icon name (mdi-file-document).</summary>
        [Column(nameof(Icon), DataType.String)]
        [StringLength(100)]
        public string? Icon { get; set; }

        [Column(nameof(ListOrder), DataType.Int)]
        [Required]
        public int ListOrder { get; set; }

        /// <summary>Multiplies the price of a file of this type (an insert at 0.5 costs half); null is 1. A question paper's
        /// and mark scheme's is multiplied by the paper's own too. See docs/business/past-papers.md, "Prices".</summary>
        [Column(nameof(PriceMultiplier), DataType.Decimal)]
        public decimal? PriceMultiplier { get; set; }

        /// <summary>The base price of a file of this type, before pages, referee score and multipliers (0 is free). Required
        /// since 2026-12-09; before, an empty one used the file's format's from gama-api's old list (<c>PastPaperFilePrices</c>,
        /// dropped). See docs/business/past-papers.md, "Prices".</summary>
        [Column(nameof(BasePrice), DataType.Int)]
        [Required]
        public int BasePrice { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<CurriculumDocumentType> builder)
        {
            _ = builder.HasIndex(t => t.Code).IsUnique(true);
            _ = builder.HasIndex(t => t.LegacyId).IsUnique(true).HasFilter("[LegacyId] IS NOT NULL");
            _ = builder.Property(t => t.PriceMultiplier).HasPrecision(9, 4);
        }
    }
}
