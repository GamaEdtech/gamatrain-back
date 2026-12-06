namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    [Table(nameof(FileDownloadEvent))]
    public sealed class FileDownloadEvent : IEntity<FileDownloadEvent, long>, ICreationDate
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }

        [Column(nameof(PaperId), DataType.Long)]
        public long PaperId { get; set; }

        [Column(nameof(FileId), DataType.Long)]
        public long FileId { get; set; }

        [Column(nameof(PaperTitle), DataType.UnicodeString)]
        [Required, StringLength(512)]
        public string PaperTitle { get; set; } = string.Empty;

        [Column(nameof(BoardId), DataType.Int)]
        public int? BoardId { get; set; }

        [Column(nameof(ClassificationId), DataType.Int)]
        public int? ClassificationId { get; set; }

        [Column(nameof(Classification), DataType.UnicodeString)]
        [StringLength(200)]
        public string? Classification { get; set; }

        [Column(nameof(FileType), DataType.UnicodeString)]
        [Required, StringLength(32)]
        public string FileType { get; set; } = string.Empty;

        [Column(nameof(FileTypeName), DataType.UnicodeString)]
        [Required, StringLength(200)]
        public string FileTypeName { get; set; } = string.Empty;

        [Column(nameof(FileName), DataType.UnicodeString)]
        [Required, StringLength(512)]
        public string FileName { get; set; } = string.Empty;

        [Column(nameof(PaymentSource), DataType.Byte)]
        public DownloadPaymentSource PaymentSource { get; set; }

        [Column(nameof(GemsPaid), DataType.Long)]
        public long GemsPaid { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<FileDownloadEvent> builder) =>
            _ = builder.HasIndex(t => new { t.CreationDate, t.Id }).HasAnnotation("SqlServer:Include", new[]
            {
                nameof(PaperId), nameof(BoardId), nameof(ClassificationId), nameof(FileType), nameof(FileTypeName), nameof(PaymentSource), nameof(GemsPaid),
            });
    }
}
