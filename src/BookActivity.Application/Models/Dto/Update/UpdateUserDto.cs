using System;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Application.Models.Dto.Update
{
    public class UpdateUserDto : BaseDto
    {
        public string Nickname
        {
            get; set;
        }

        public string LastName
        {
            get; set;
        }
        public Guid UserId
        {
            get; set;
        }
        public string Name
        {
            get; set;
        }
        public string Description
        {
            get; set;
        }

        public IFormFile AvatarImage
        {
            get; set;
        }

        public override string Validate()
        {
            if (AvatarImage != null &&
                (AvatarImage.Length == 0 || AvatarImage.Length > 5 * 1024 * 1024 ||
                 !(AvatarImage.ContentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ?? false)))
                return "Invalid avatar image";

            return string.Empty;
        }
    }
}
