using BookActivity.Domain.Dna;

namespace BookActivity.Domain.Test;

public class BookTagTests
{
    [TestCase("  УЖАСЫ ", "хоррор")]
    [TestCase("Horror", "хоррор")]
    [TestCase("Хоррор", "хоррор")]
    [TestCase("Marketing", "маркетинг")]
    [TestCase("Проверка   бизнес–идей", "проверка бизнес-идей")]
    [TestCase("Проверка бизнес-идЕй", "проверка бизнес-идей")]
    [TestCase(".NET", ".net")]
    [TestCase("C#", "c#")]
    [TestCase("C++", "c++")]
    public void RecognizesComparableKeys(string value, string expected)
    {
        Assert.That(BookTag.Parse(value).Key, Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("https://spam.org")]
    [TestCase("spam.org")]
    [TestCase("Промо\nтекст")]
    [TestCase("<script>")]
    [TestCase("0123456")]
    [TestCase("Прикладная")]
    [TestCase(" для  НАЧИНАЮЩИХ ")]
    [TestCase("Длинная строка из описания книги вместо короткого названия метки")]
    public void SkipsInvalidLabels(string value)
    {
        Assert.That(BookTag.Parse(value), Is.Null);
    }
}
