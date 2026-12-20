using BookActivity.Domain.Models;
using HotChocolate.Types;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class BookNoteType : ObjectType<BookNote>
{
    protected override void Configure(IObjectTypeDescriptor<BookNote> descriptor)
    {
        descriptor.Ignore(n => n.QuoteLocation);
        descriptor.Ignore(n => n.QuoteFileVersion);
    }
}
