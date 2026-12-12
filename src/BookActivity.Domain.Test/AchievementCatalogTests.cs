using System.Security.Cryptography;
using System.Text;
using BookActivity.Domain.Achievements;

namespace BookActivity.Domain.Test;

public class AchievementCatalogTests
{
    [Test]
    public void PersistentIdsMatchTheClientCatalog()
    {
        var rules = AchievementCatalog.All;
        var ids = rules.Select(rule => rule.Id).Order(StringComparer.Ordinal).ToArray();

        Assert.That(ids, Has.Length.EqualTo(100));
        Assert.That(ids, Is.Unique);
        Assert.That(rules.All(rule => rule.Threshold > 0), Is.True);
        // The client repository verifies the same set independently in achievements.test.ts.
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", ids)));
        Assert.That(Convert.ToHexStringLower(digest),
            Is.EqualTo("7bd85126b88c50eb2f581b178740d8835582461b5a45464c07eaec8c00796140"));
    }

    [TestCase("  fantasy  ", "fantasy")]
    [TestCase("Фэнтези", "fantasy")]
    [TestCase("ДЕТЕКТИВЫ", "detective")]
    [TestCase("Mystery", "detective")]
    [TestCase(" IT ", "technology")]
    [TestCase("Научная фантастика", "science-fiction")]
    [TestCase("Unclassified", null)]
    [TestCase(null, null)]
    public void GenreAwardsRecognizeSeededAndTranslatedCategories(string title, string expectedMetric)
    {
        var metric = AchievementCatalog.GenreMetric(title);

        Assert.That(metric, Is.EqualTo(expectedMetric));
        if (metric != null)
            Assert.That(AchievementCatalog.All.Any(rule => rule.Metric == metric && rule.Threshold == 5), Is.True);
    }
}
