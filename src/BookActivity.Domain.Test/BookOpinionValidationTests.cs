using BookActivity.Domain.Commands.BookOpinionCommads;
using BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;

namespace BookActivity.Domain.Test;

public class BookOpinionValidationTests
{
    [Test]
    public void ReactionRequiresAllThreeIdentifiersWithOneError()
    {
        var validator = new BookOpinionReactionValidation();
        var id = Guid.NewGuid();
        Assert.That(validator.Validate((id, id, id)).IsValid, Is.True);

        foreach (var value in new[] { (Guid.Empty, id, id), (id, Guid.Empty, id), (id, id, Guid.Empty), (Guid.Empty, Guid.Empty, Guid.Empty) })
        {
            var result = validator.Validate(value);
            Assert.That(result.Errors.Select(error => (error.PropertyName, error.ErrorMessage)),
                Is.EqualTo(new[] { ("", "Book, review author and user are required.") }));
        }
    }

    [Test]
    public void ReviewReportsTheSameErrorsInTheSameOrder()
    {
        var command = new AddBookOpinionCommand { Grade = float.NaN, Descriptions = new string('x', 1001) };

        Assert.That(command.IsValid(), Is.False);
        Assert.That(command.ValidationResult.Errors.Select(error => (error.PropertyName, error.ErrorMessage)), Is.EqualTo(new[]
        {
            ("", "Book and user are required."),
            ("Grade", "Grade must be between 0 and 5."),
            ("Descriptions", "Review must not exceed 1000 characters.")
        }));
    }

    [TestCase(float.NaN, false)]
    [TestCase(float.NegativeInfinity, false)]
    [TestCase(float.PositiveInfinity, false)]
    [TestCase(-0.1f, false)]
    [TestCase(0f, true)]
    [TestCase(5f, true)]
    [TestCase(5.1f, false)]
    public void ReviewEnforcesGradeRange(float grade, bool valid)
    {
        var command = new AddBookOpinionCommand { BookId = Guid.NewGuid(), UserId = Guid.NewGuid(), Grade = grade, Descriptions = "Review" };

        Assert.That(command.IsValid(), Is.EqualTo(valid));
    }

    [TestCase(1000, true)]
    [TestCase(1001, false)]
    public void ReviewEnforcesTextLength(int length, bool valid)
    {
        var command = new AddBookOpinionCommand { BookId = Guid.NewGuid(), UserId = Guid.NewGuid(), Descriptions = new string('x', length) };

        Assert.That(command.IsValid(), Is.EqualTo(valid));
    }
}
