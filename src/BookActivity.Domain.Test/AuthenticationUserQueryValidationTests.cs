using BookActivity.Domain.Queries.AppUserQueries.AuthenticationUser;

namespace BookActivity.Domain.Test;

public class AuthenticationUserQueryValidationTests
{
    [TestCase(null, "password", false)]
    [TestCase("  ", "password", false)]
    [TestCase("user@example.com", null, false)]
    [TestCase("user@example.com", "", false)]
    [TestCase("user@example.com", " ", true)]
    [TestCase(" user@example.com ", "password", true)]
    public void ValidatesCredentialsWithoutRejectingWhitespacePassword(string email, string password, bool valid)
    {
        var query = new AuthenticationUserQuery { Email = email, Password = password };

        Assert.That(new AuthenticationUserQueryValidation().Validate(query).IsValid, Is.EqualTo(valid));
    }
}
