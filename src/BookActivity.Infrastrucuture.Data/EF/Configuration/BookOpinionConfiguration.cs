using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookActivity.Infrastructure.Data.EF.Configuration
{
    internal sealed class BookOpinionConfiguration : IEntityTypeConfiguration<BookOpinion>
    {
        public void Configure(EntityTypeBuilder<BookOpinion> builder)
        {
            builder.Property(o => o.Description).HasMaxLength(1000).IsRequired();
            builder.ToTable(t => t.HasCheckConstraint("CK_BookOpinions_Grade", "\"Grade\" >= 0 AND \"Grade\" <= 5"));
            builder.HasKey(o => new { o.BookId, o.UserId });
            builder.HasIndex(o => o.Id).IsUnique();

            builder.HasMany(o => o.Likes)
                .WithOne(l => l.BookOpinion)
                .OnDelete(DeleteBehavior.NoAction)
                .HasForeignKey(o => new { o.BookId, o.UserIdOpinion });

            builder.HasMany(o => o.Dislikes)
                .WithOne(l => l.BookOpinion)
                .OnDelete(DeleteBehavior.NoAction)
                .HasForeignKey(o => new { o.BookId, o.UserIdOpinion });
        }
    }
}
