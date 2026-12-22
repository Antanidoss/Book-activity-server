using BookActivity.Domain.Dna;

namespace BookActivity.Domain.Test;

public class ReadingStyleTests
{
    [Test]
    public void ReclassificationReplacesIncompatibleTraitsButPreservesTags()
    {
        var analysis = new BookAnalysis();
        analysis.Complete(DateTime.UtcNow, [new DnaTrait("humor", 4, "Юмор")], ["marketing"]);
        analysis.Complete(DateTime.UtcNow, [new DnaTrait("methods", 5, "Методы")], [],
            new ReadingStyle(["business"], [4, 0, 0, 0, 0], []));
        Assert.That(analysis.Traits().Single().Key, Is.EqualTo("methods"));
        Assert.That(analysis.TagKeys, Is.EqualTo(new[] { "marketing" }));
    }

    [Test]
    public void OnlyNonfictionHasStyleAndFocusIsSpecificToBusiness()
    {
        Assert.That(ReadingStyle.Supports([], "guidance"), Is.False);
        Assert.That(ReadingStyle.Supports(["fiction"], "application"), Is.False);
        Assert.That(ReadingStyle.Supports(["fiction", "science"], "difficulty"), Is.True);
        Assert.That(ReadingStyle.Supports(["science"], "focus"), Is.False);
        Assert.That(ReadingStyle.Supports(["business"], "focus"), Is.True);
        Assert.That(ReadingStyle.Supports(["business"], "invented"), Is.False);
    }

    [Test]
    public void KeepsBothExtremesAndNeverFillsUnknownValuesWithTheMidpoint()
    {
        var style = new ReadingStyle(["technology"], [1, 0, 3, 5, 4], ["diagrams"]);
        var axes = style.Axes([]);
        Assert.That(axes.Select(a => a.Score), Is.EqualTo(new[] { 1, 3, 5 }));
        Assert.That(axes.Select(a => a.Key), Is.EqualTo(new[] { "application", "guidance", "illustration" }));
        Assert.That(axes.All(a => a.Source == "ai"), Is.True);
    }
}
