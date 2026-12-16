using System;

namespace BookActivity.Shared.Models
{
    public sealed class AuthenticationResult
    {
        public Guid UserId
        {
            get; set;
        }
        public string UserName
        {
            get; set;
        }
        public bool IsDemo
        {
            get; set;
        }

        public string Email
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

        public AuthenticationResult(Guid userId, string userName, string email, byte[] avatarImage, string[] roles)
        {
            UserId = userId;
            UserName = userName;
            Email = email;
            AvatarImage = avatarImage;
            Roles = roles;
        }
    }
}
