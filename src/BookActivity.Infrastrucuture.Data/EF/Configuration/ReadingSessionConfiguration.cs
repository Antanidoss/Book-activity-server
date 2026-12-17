using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookActivity.Infrastructure.Data.EF.Configuration;

internal sealed class ReadingSessionConfiguration : IEntityTypeConfiguration<ReadingSession>
{
    public void Configure(EntityTypeBuilder<ReadingSession> builder)
    {
        builder.HasOne<ActiveBook>().WithMany().HasForeignKey(s => s.ActiveBookId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => s.UserId).IsUnique().HasFilter("\"FinishedAt\" IS NULL");
        builder.HasIndex(s => new { s.UserId, s.FinishedAt });
        builder.Property(s => s.Version).IsConcurrencyToken();
    }
}
