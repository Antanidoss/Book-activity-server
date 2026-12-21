using System;

namespace BookActivity.Shared.Models
{
    public class CurrentUser
    {
        public const string RegistrationSessionKey = "book-activity:registration-session";

        public bool RegistrationSession
        {
            get; set;
        }

        public Guid Id
        {
            get; set;
        }
        public string Email
        {
            get; set;
        }

        public bool HasPassword
        {
            get; set;
        }

        public bool IsDemo
        {
            get; set;
        }

        public string UserName
        {
            get; set;
        }
        public byte[] AvatarImage
        {
            get; set;
        }
        public string[] Roles
        {
            get; set;
        }
    }
}
