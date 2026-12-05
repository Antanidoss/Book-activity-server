using BookActivity.Domain.Commands.BookCommands.UpdateBook;
using FluentValidation;

namespace BookActivity.Domain.Test;

public class UpdateBookRelationshipsValidationTests
{
    [Test]
    public void EmptySelectionsAreRejectedIndependently()
    {
        var validator = new UpdateBookRelationshipsValidation();
        var values = (Array.Empty<Guid>(), Array.Empty<Guid>());

        var authors = validator.Validate(values, options => options.IncludeRuleSets("Authors"));
        var categories = validator.Validate(values, options => options.IncludeRuleSets("Categories"));

        Assert.That(authors.Errors.Single().ErrorMessage, Is.EqualTo("Select valid authors."));
        Assert.That(categories.Errors.Single().ErrorMessage, Is.EqualTo("Select valid categories."));
        Assert.That(validator.Validate(((Guid[])null, (Guid[])null), options => options.IncludeAllRuleSets()).IsValid, Is.True);
    }

}
