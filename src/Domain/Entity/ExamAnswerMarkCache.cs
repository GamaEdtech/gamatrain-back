namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;

    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    using DataType = GamaEdtech.Common.Data.DataType;

    /// <summary>
    /// An AI mark of one written answer, kept so the same answer to the same question is never sent to the AI twice
    /// (docs/business/exams-and-content.md, "AI marking"). Keyed by the question, a hash of what the question was when it was
    /// marked (its text, worked answer and mark points: editing any of them makes a new key, so old marks are never reused) and
    /// a hash of the normalised answer. Trusted for another student only once two separate AI markings agreed
    /// (<see cref="Confirmations"/> of 2 or more).
    /// </summary>
    [Table(nameof(ExamAnswerMarkCache))]
    public class ExamAnswerMarkCache : IEntity<ExamAnswerMarkCache, long>, ICreationDate
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(QuestionId), DataType.Long)]
        [Required]
        public long QuestionId { get; set; }

        /// <summary>SHA-256 (hex) of the question's text, worked answer and mark points when it was marked.</summary>
        [Column(nameof(QuestionHash), DataType.String)]
        [StringLength(64)]
        [Required]
        public required string QuestionHash { get; set; }

        /// <summary>SHA-256 (hex) of the normalised answer (case, spaces and HTML set aside).</summary>
        [Column(nameof(AnswerHash), DataType.String)]
        [StringLength(64)]
        [Required]
        public required string AnswerHash { get; set; }

        [Column(nameof(Awarded), DataType.Int)]
        [Required]
        public int Awarded { get; set; }

        [Column(nameof(Max), DataType.Int)]
        [Required]
        public int Max { get; set; }

        /// <summary>The mark point ids met, comma separated ("1,3"); empty for none.</summary>
        [Column(nameof(PointsMet), DataType.String)]
        [StringLength(100)]
        [Required]
        public required string PointsMet { get; set; }

        /// <summary>The AI's short feedback to the student.</summary>
        [Column(nameof(Feedback), DataType.UnicodeString)]
        [StringLength(500)]
        public string? Feedback { get; set; }

        /// <summary>How many separate AI markings gave these same points; 2 or more is trusted.</summary>
        [Column(nameof(Confirmations), DataType.Int)]
        [Required]
        public int Confirmations { get; set; }

        /// <summary>How many answers were marked from this entry without an AI call.</summary>
        [Column(nameof(Uses), DataType.Int)]
        [Required]
        public int Uses { get; set; }

        /// <summary>The model that marked it, so entries of a retired model can be found.</summary>
        [Column(nameof(Model), DataType.String)]
        [StringLength(100)]
        public string? Model { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<ExamAnswerMarkCache> builder) =>
            _ = builder.HasIndex(t => new { t.QuestionId, t.QuestionHash, t.AnswerHash }).IsUnique();
    }
}
