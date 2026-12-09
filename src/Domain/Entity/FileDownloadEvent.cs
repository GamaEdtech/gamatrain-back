namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    [Table(nameof(FileDownloadEvent))]
    public sealed class FileDownloadEvent : IEntity<FileDownloadEvent, long>, ICreationDate
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }

        [Column(nameof(ContentType), DataType.Byte)]
        [Required]
        public PurchasableContentType ContentType { get; set; }

        [Column(nameof(ContentId), DataType.Long)]
        public long ContentId { get; set; }

        [Column(nameof(Variant), DataType.UnicodeString)]
        [Required, StringLength(50)]
        public string Variant { get; set; } = string.Empty;

        [Column(nameof(ContentTitle), DataType.UnicodeString)]
        [Required, StringLength(512)]
        public string ContentTitle { get; set; } = string.Empty;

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
        [Required]
        public DownloadPaymentSource PaymentSource { get; set; }

        [Column(nameof(Channel), DataType.Byte)]
        [Required]
        public DownloadChannel Channel { get; set; }

        [Column(nameof(PurchaseId), DataType.Long)]
        public long? PurchaseId { get; set; }
        public ContentPurchase? Purchase { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<FileDownloadEvent> builder)
        {
            _ = builder.OwnEnumeration<FileDownloadEvent, PurchasableContentType, byte>(t => t.ContentType);
            _ = builder.OwnEnumeration<FileDownloadEvent, DownloadPaymentSource, byte>(t => t.PaymentSource);
            _ = builder.OwnEnumeration<FileDownloadEvent, DownloadChannel, byte>(t => t.Channel);
            _ = builder.HasOne(t => t.Purchase).WithMany().HasForeignKey(t => t.PurchaseId).OnDelete(DeleteBehavior.SetNull);
            _ = builder.HasIndex(t => new { t.ContentType, t.CreationDate, t.Id }).HasAnnotation("SqlServer:Include", new[]
            {
                nameof(ContentId), nameof(BoardId), nameof(ClassificationId), nameof(FileType), nameof(FileTypeName),
                nameof(PaymentSource), nameof(Channel),
            });
        }
    }
}
