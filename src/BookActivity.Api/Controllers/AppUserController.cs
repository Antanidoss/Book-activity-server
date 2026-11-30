using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Api.Common.Models;
using BookActivity.Application.Interfaces.Services;
using BookActivity.Application.Models;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using BookActivity.Domain.Models;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.AppUserService)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public sealed class AppUserController : BaseController
    {
        private readonly IAppUserService _appUserService;

        public AppUserController(IAppUserService appUserService, CurrentUser currentUser = null) : base(currentUser)
        {
            _appUserService = appUserService;
        }

        [HttpPost(ApiConstants.AddUserMethod)]
        [EnableRateLimiting("account")]
        [DtoValidator]
        public async Task<IActionResult> AddAsync([FromForm] CreateUserDto createUserModel)
        {
            return (await _appUserService.AddAsync(createUserModel)).ToActionResult();
        }

        [HttpPost(ApiConstants.AuthenticationMethod)]
        [EnableRateLimiting("account")]
        public async Task<ApiResult<AuthenticationResult>> AuthenticationAsync([FromBody] AuthenticationModel authenticationModel)
        {
            return (await _appUserService.AuthenticationAsync(authenticationModel)).ToApiResult();
        }

        [HttpPut(ApiConstants.SubscribeAppUserMethod)]
        [Authorize]
        public async Task<ActionResult> SubscribeAsync([FromQuery] Guid subscribedUserId)
        {
            return (await _appUserService.SubscribeAsync(_currentUser.Id, subscribedUserId)).ToActionResult();
        }

        [HttpGet(ApiConstants.GetCurrentUserMethod)]
        [Authorize]
        public ApiResult<CurrentUser> GetCurrentUserAsync()
        {
            return _currentUser.ToApiResult();
        }

        [HttpPost("logout")]
        [Authorize]
        public async Task<IActionResult> LogoutAsync([FromServices] UserManager<AppUser> userManager,
            [FromServices] SignInManager<AppUser> signIn)
        {
            var user = await userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();
            var result = await userManager.UpdateSecurityStampAsync(user);
            if (!result.Succeeded)
                return StatusCode(500);
            await signIn.SignOutAsync();
            return NoContent();
        }

        [HttpPut(ApiConstants.UpdateUserMethod)]
        [Authorize]
        [DtoValidator]
        public async Task<ActionResult> UpdateAsync([FromForm] UpdateUserDto updateUserModel)
        {
            updateUserModel.UserId = _currentUser.Id;

            return (await _appUserService.UpdateAsync(updateUserModel)).ToActionResult();
        }

        [HttpDelete(ApiConstants.UnsubscribeAppUserMethod)]
        [Authorize]
        public async Task<ActionResult> UnsubscribeAsync([FromQuery] Guid unsubscribedUserId)
        {
            return (await _appUserService.UnsubscribeAsync(_currentUser.Id, unsubscribedUserId)).ToActionResult();
        }
    }
}
