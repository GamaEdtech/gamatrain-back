namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    /// <summary>
    /// A paper or exam a signed-in user saved to come back to (2026-12-05; gama-api's <c>bookmarks</c> before, which could only
    /// add). One row per user and item. See docs/business/support-and-social.md, "Bookmarks".
    /// </summary>
    [Table(nameof(Bookmark))]
    public class Bookmark : IEntity<Bookmark, long>, IUserId<long>
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(UserId), DataType.Long)]
        [Required]
        public long UserId { get; set; }
        public ApplicationUser? User { get; set; }

        [Column(nameof(ContentType), DataType.Byte)]
        [Required]
        public BookmarkContentType ContentType { get; set; } = BookmarkContentType.Paper;

        /// <summary>The paper's or exam's id (no foreign key: the kinds live in different tables).</summary>
        [Column(nameof(ContentId), DataType.Long)]
        [Required]
        public long ContentId { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        public void Configure([NotNull] EntityTypeBuilder<Bookmark> builder)
        {
            _ = builder.OwnEnumeration<Bookmark, BookmarkContentType, byte>(t => t.ContentType);

            // One bookmark per user and item: saving twice is a no-op, and the user's list reads this index newest first.
            _ = builder.HasIndex(t => new { t.UserId, t.ContentType, t.ContentId }).IsUnique();
            _ = builder.HasIndex(t => new { t.UserId, t.CreationDate });
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
