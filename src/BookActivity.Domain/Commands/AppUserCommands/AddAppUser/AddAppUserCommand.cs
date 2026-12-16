namespace BookActivity.Domain.Commands.AppUserCommands.AddAppUser
{
    public sealed class AddAppUserCommand : AppUserCommand
    {
        public string VerificationCode
        {
            get; set;
        }

    }
}
