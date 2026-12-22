using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookActivity.Infrastructure.Data.EF.Configuration
{
    internal sealed class AuthorConfiguration : IEntityTypeConfiguration<Author>
    {
        public void Configure(EntityTypeBuilder<Author> builder)
        {
            builder.Property(a => a.FirstName).HasMaxLength(Author.MaxNameLength).IsRequired();
            builder.Property(a => a.Surname).HasMaxLength(Author.MaxNameLength).IsRequired();
            builder.Property(a => a.OriginalName).HasMaxLength(2 * Author.MaxNameLength + 1);
            builder.Property(a => a.OpenLibraryAuthorKey).HasMaxLength(OpenLibraryRecord.MaxKeyLength);
            builder.HasIndex(a => a.OpenLibraryAuthorKey).IsUnique();
        }
    }
}
