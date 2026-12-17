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

        Assert.That(ids, Has.Length.EqualTo(105));
        Assert.That(ids, Is.Unique);
        Assert.That(rules.All(rule => rule.Threshold > 0), Is.True);
        // The client repository verifies the same set independently in achievements.test.ts.
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", ids)));
        Assert.That(Convert.ToHexStringLower(digest),
            Is.EqualTo("ccb89c004ec7664c23b4fcaf0a4fe885b033a03a220497b1870855d48d58d0ab"));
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
