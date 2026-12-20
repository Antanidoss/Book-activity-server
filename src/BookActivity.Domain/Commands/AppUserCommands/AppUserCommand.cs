using System;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Commands.AppUserCommands
{
    public class AppUserCommand : Command
    {
        internal const int MaxAvatarBytes = 5 * 1024 * 1024;
        public const int MaxFormBytes = MaxAvatarBytes + 64 * 1024;

        public Guid AppUserId
        {
            get; set;
        }
        public string Name
        {
            get; set;
        }
        public string Nickname
        {
            get; set;
        }

        public string LastName
        {
            get; set;
        }
        public string Email
        {
            get; set;
        }
        public string Password
        {
            get; set;
        }

        public IFormFile AvatarImage
        {
            get; set;
        }
        public string Description
        {
            get; set;
        }
    }
}
