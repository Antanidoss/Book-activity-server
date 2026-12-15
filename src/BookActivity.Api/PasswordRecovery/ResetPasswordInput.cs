namespace BookActivity.Api.PasswordRecovery;

public sealed class ResetPasswordInput
{
    public Guid UserId
    {
        get; init;
    }

    public string Token
    {
        get; init;
    }

    public string Password
    {
        get; init;
    }
}
