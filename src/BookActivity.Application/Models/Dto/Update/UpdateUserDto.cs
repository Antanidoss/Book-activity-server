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
            return string.Empty;
        }
    }
}
