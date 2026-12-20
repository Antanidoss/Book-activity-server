using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Api.Common.Models;
using AutoMapper;
using BookActivity.Application.Models;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Validations;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Commands.AppUserCommands.AddAppUser;
using BookActivity.Domain.Commands.AppUserCommands.Logout;
using BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;
using BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;
using BookActivity.Domain.Commands.AppUserCommands.UnsubscribeAppUser;
using BookActivity.Domain.Commands.AppUserCommands.UpdateAppUser;
using BookActivity.Domain.Queries.AppUserQueries.AuthenticationUser;
using BookActivity.Api.Middleware;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.AppUserService)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public sealed class AppUserController : BaseController
    {
        private readonly IMediatorHandler _mediator;
        private readonly IMapper _mapper;

        public AppUserController(IMediatorHandler mediator, IMapper mapper, CurrentUser currentUser = null)
            : base(currentUser)
        {
            _mediator = mediator;
            _mapper = mapper;
        }

        [HttpPost(ApiConstants.AddUserMethod)]
        [RequestSizeLimit(AppUserCommand.MaxFormBytes)]
        [EnableRateLimiting(ApiConstants.AccountRateLimit)]
        [DtoValidator]
        public async Task<IActionResult> AddAsync([FromForm] CreateUserDto createUserModel)
        {
            return (await _mediator.SendCommandAsync(_mapper.Map<AddAppUserCommand>(createUserModel))).ToActionResult();
        }

        [HttpPost(ApiConstants.AuthenticationMethod)]
        [EnableRateLimiting(ApiConstants.AccountRateLimit)]
        public async Task<ApiResult<AuthenticationResult>> AuthenticationAsync(
            [FromBody] AuthenticationModel authenticationModel)
        {
            CommonValidator.ThrowExceptionIfNull(authenticationModel);
            var query = _mapper.Map<AuthenticationUserQuery>(authenticationModel);
            var configuration = HttpContext?.RequestServices.GetService<IConfiguration>();
            if (!string.IsNullOrWhiteSpace(configuration?["AdminAddress"]))
            {
                var origins = TrustedOriginMiddleware.GetOrigins(configuration);
                query.RequireAdmin = string.Equals(Request.Headers.Origin, origins[1], StringComparison.OrdinalIgnoreCase);
            }

            var result = (await _mediator.SendQueryAsync(query)).ToApiResult();
            if (!result.Success)
                result.ErrorCode = (int)ApiErrorCode.InvalidCredentials;
            return result;
        }

        [HttpPut(ApiConstants.SubscribeAppUserMethod)]
        [Authorize]
        public async Task<ActionResult> SubscribeAsync([FromQuery] Guid subscribedUserId)
        {
            return (await _mediator.SendCommandAsync(
                new SubscribeAppUserCommand(subscribedUserId, _currentUser.Id))).ToActionResult();
        }

        [HttpGet(ApiConstants.GetCurrentUserMethod)]
        [Authorize]
        public ApiResult<CurrentUser> GetCurrentUserAsync()
        {
            return _currentUser.ToApiResult();
        }

        [HttpPost("logout")]
        [Authorize]
        public async Task<IActionResult> LogoutAsync([FromServices] MediatR.ISender mediator)
        {
            var result = await mediator.Send(new LogoutCommand(User));
            return result switch
            {
                LogoutStatus.Success => NoContent(),
                LogoutStatus.UserNotFound => Unauthorized(),
                _ => StatusCode(500)
            };
        }

        [HttpPut(ApiConstants.UpdateUserMethod)]
        [RequestSizeLimit(AppUserCommand.MaxFormBytes)]
        [Authorize]
        [DtoValidator]
        public async Task<ActionResult> UpdateAsync([FromForm] UpdateUserDto updateUserModel)
        {
            updateUserModel.UserId = _currentUser.Id;

            CommonValidator.ThrowExceptionIfEmpty(updateUserModel.UserId, nameof(updateUserModel.UserId));
            return (await _mediator.SendCommandAsync(
                _mapper.Map<UpdateAppUserCommand>(updateUserModel))).ToActionResult();
        }

        [HttpPut("wanted-books/{bookId}")]
        [Authorize]
        public async Task<IActionResult> SetWantedBook(
            Guid bookId, [FromBody] bool wanted, [FromServices] MediatR.ISender mediator,
            CancellationToken cancellationToken)
        {
            var updated = await mediator.Send(new SetWantedBook(_currentUser.Id, bookId, wanted), cancellationToken);
            return updated ? NoContent() : BadRequest();
        }

        [HttpPut("favorite-categories")]
        [Authorize]
        public async Task<IActionResult> UpdateFavoriteCategories(
            [FromBody] Guid[] categoryIds, [FromServices] MediatR.ISender mediator,
            CancellationToken cancellationToken)
        {
            var updated = await mediator.Send(
                new SetFavoriteCategories(_currentUser.Id, categoryIds), cancellationToken);
            return updated ? NoContent() : BadRequest();
        }

        [HttpDelete(ApiConstants.UnsubscribeAppUserMethod)]
        [Authorize]
        public async Task<ActionResult> UnsubscribeAsync([FromQuery] Guid unsubscribedUserId)
        {
            return (await _mediator.SendCommandAsync(
                new UnsubscribeAppUserCommand(unsubscribedUserId, _currentUser.Id))).ToActionResult();
        }
    }
}
