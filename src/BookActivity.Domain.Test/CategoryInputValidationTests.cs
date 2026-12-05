using BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;
using BookActivity.Domain.Commands.CategoryCommands.CreateCategory;

namespace BookActivity.Domain.Test;

public class CategoryInputValidationTests
{
    [TestCase(null, false)]
    [TestCase("  ", false)]
    [TestCase(" bad\0title ", false)]
    [TestCase(" Fantasy ", true)]
    public void CategoryTitleValidationMatchesTrimmedInput(string title, bool valid)
    {
        Assert.That(new CreateCategoryCommandValidation().Validate(new CreateCategoryCommand(title)).IsValid, Is.EqualTo(valid));
    }

    [Test]
    public void CategoryTitleLengthIsMeasuredAfterTrimming()
    {
        var validator = new CreateCategoryCommandValidation();

        Assert.That(validator.Validate(new CreateCategoryCommand(" " + new string('a', 100) + " ")).IsValid, Is.True);
        Assert.That(validator.Validate(new CreateCategoryCommand(new string('a', 101))).IsValid, Is.False);
    }

    [Test]
    public void FavoriteCategoriesAcceptsEmptyAndThreeDistinctIdsOnly()
    {
        var validator = new SetFavoriteCategoriesValidation();
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();

        Assert.That(validator.Validate(new SetFavoriteCategories(Guid.NewGuid(), null)).IsValid, Is.False);
        Assert.That(validator.Validate(new SetFavoriteCategories(Guid.NewGuid(), Array.Empty<Guid>())).IsValid, Is.True);
        Assert.That(validator.Validate(new SetFavoriteCategories(Guid.NewGuid(), ids[..3])).IsValid, Is.True);
        Assert.That(validator.Validate(new SetFavoriteCategories(Guid.NewGuid(), ids)).IsValid, Is.False);
        Assert.That(validator.Validate(new SetFavoriteCategories(Guid.NewGuid(), [ids[0], ids[0]])).IsValid, Is.False);
    }
}
