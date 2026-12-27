using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookActivity.Infrastructure.Data.EF.Configuration
{
    internal sealed class BookConfiguration : IEntityTypeConfiguration<Book>
    {
        public void Configure(EntityTypeBuilder<Book> builder)
        {
            builder.HasIndex(x => x.Title).IsUnique();

            builder.Property(x => x.Title).HasMaxLength(Book.MaxTitleLength).IsRequired();
            builder.Property(x => x.Isbn).HasMaxLength(17).IsRequired(false);
            builder.Property(x => x.GoogleCoverIsbn).HasMaxLength(13);
            builder.Property(x => x.Description).HasMaxLength(Book.MaxDescriptionLength).IsRequired();
            builder.Property(x => x.ImageData).IsRequired();
        }
    }
}
