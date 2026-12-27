using BookActivity.Domain.Models;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record ReaderPicksPage(ReaderSection[] Sections)
{
    public IEnumerable<AppUser> Readers =>
        Sections.SelectMany(section => section.Items).Select(item => item.Reader).DistinctBy(reader => reader.Id);
}
