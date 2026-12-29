namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// Where a checkout came from and how it ended, one row per first-subscription payment, for the admin's purchase funnel.
    /// The first half is written when the checkout opens, the second by the <c>EnrichCheckouts</c> job once the payment is
    /// closed. Analytics only: nothing may grant, charge or refuse anything based on it (the browser sends most of the first
    /// half). Never store an IP address, a query string, or card details other than the card's country here. See
    /// docs/business/purchase-funnel.md.
    /// </summary>
    [Table(nameof(CheckoutInsight))]
    public class CheckoutInsight : IEntity<CheckoutInsight, long>, ICreationDate
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(PaymentId), DataType.Long)]
        [Required]
        public long PaymentId { get; set; }
        public Payment? Payment { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        /// <summary>The visitor's country (ISO 3166-1 alpha-2) when the checkout opened; null for older payments.</summary>
        [Column(nameof(Country), DataType.String)]
        [StringLength(2)]
        public string? Country { get; set; }

        /// <summary>Desktop, Mobile or Tablet.</summary>
        [Column(nameof(Device), DataType.String)]
        [StringLength(20)]
        public string? Device { get; set; }

        /// <summary>Website, Pwa (the installed web app) or AndroidApp (the Play Store app).</summary>
        [Column(nameof(Platform), DataType.String)]
        [StringLength(20)]
        public string? Platform { get; set; }

        /// <summary>The page the plan was chosen on, without its query string.</summary>
        [Column(nameof(Path), DataType.UnicodeString)]
        [StringLength(300)]
        public string? Path { get; set; }

        /// <summary>Paper, Exam, Tutorial or Post, read from <see cref="Path"/>.</summary>
        [Column(nameof(ContentType), DataType.String)]
        [StringLength(20)]
        public string? ContentType { get; set; }

        [Column(nameof(ContentId), DataType.Long)]
        public long? ContentId { get; set; }

        /// <summary>Search, AiAssistant, Social, Email, Campaign, Referral or Direct.</summary>
        [Column(nameof(Channel), DataType.String)]
        [StringLength(20)]
        public string? Channel { get; set; }

        /// <summary>The host the visit came from.</summary>
        [Column(nameof(Referrer), DataType.String)]
        [StringLength(100)]
        public string? Referrer { get; set; }

        [Column(nameof(UtmSource), DataType.UnicodeString)]
        [StringLength(100)]
        public string? UtmSource { get; set; }

        [Column(nameof(UtmMedium), DataType.UnicodeString)]
        [StringLength(100)]
        public string? UtmMedium { get; set; }

        [Column(nameof(UtmCampaign), DataType.UnicodeString)]
        [StringLength(100)]
        public string? UtmCampaign { get; set; }

        /// <summary>When the gateway was asked how the checkout ended; null until then.</summary>
        [Column(nameof(CheckedDate), DataType.DateTimeOffset)]
        public DateTimeOffset? CheckedDate { get; set; }

        /// <summary>Lookups the gateway answered with "no such checkout"; given up after a few.</summary>
        [Column(nameof(FailedLookups), DataType.Int)]
        [Required]
        public int FailedLookups { get; set; }

        /// <summary>The customer submitted a card (paid or not); false: they left without trying one.</summary>
        [Column(nameof(TriedCard), DataType.Boolean)]
        [Required]
        public bool TriedCard { get; set; }

        /// <summary>Why the last card try of an unpaid checkout failed, in the gateway's own code (e.g. <c>insufficient_funds</c>).</summary>
        [Column(nameof(DeclineCode), DataType.String)]
        [StringLength(50)]
        public string? DeclineCode { get; set; }

        /// <summary>The country of the bank that issued the card (ISO 3166-1 alpha-2).</summary>
        [Column(nameof(CardCountry), DataType.String)]
        [StringLength(2)]
        public string? CardCountry { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<CheckoutInsight> builder)
        {
            _ = builder.HasIndex(t => t.PaymentId).IsUnique();
            _ = builder.HasOne(t => t.Payment).WithMany().HasForeignKey(t => t.PaymentId).OnDelete(DeleteBehavior.NoAction);
        }
    }
}
