using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookActivity.Infrastructure.Data.EF.Configuration;

internal sealed class BookShelfItemConfiguration : IEntityTypeConfiguration<BookShelfItem>
{
    public void Configure(EntityTypeBuilder<BookShelfItem> builder)
    {
        builder.HasKey(i => new { i.ShelfId, i.BookId });
        builder.HasOne<BookShelf>().WithMany(s => s.Items).HasForeignKey(i => i.ShelfId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(i => i.Book).WithMany().HasForeignKey(i => i.BookId).OnDelete(DeleteBehavior.Cascade);
    }
}
