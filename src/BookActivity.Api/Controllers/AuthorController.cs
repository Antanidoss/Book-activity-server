using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Api.Common.Models;
using AutoMapper;
using BookActivity.Application.Extensions;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Domain.Commands.AuthorCommands.AddAuthor;
using BookActivity.Domain.Interfaces;
using Microsoft.AspNetCore.Mvc;
using BookActivity.Api.Attributes;
using BookActivity.Shared.Constants;
using System.Linq;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.AuthorService)]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public sealed class AuthorController : BaseController
    {
        private readonly IMediatorHandler _mediator;
        private readonly IMapper _mapper;

        public AuthorController(IMediatorHandler mediator, IMapper mapper)
        {
            _mediator = mediator;
            _mapper = mapper;
        }

        [HttpPost(ApiConstants.AddAuthorMethod)]
        [DtoValidator]
        public async Task<ActionResult<ApiResult<Guid>>> AddAuthorAsync(CreateAuthorDto createAuthor)
        {
            createAuthor.Validate();
            var command = _mapper.Map<AddAuthorCommand>(createAuthor);
            var result = await _mediator.SendCommandAsync(command);
            if (result.Errors.Any(error => error.ErrorCode == AddAuthorCommand.InvalidNameErrorCode.ToString()))
                return BadRequest(new
                {
                    errorCode = AddAuthorCommand.InvalidNameErrorCode
                });

            return result.ToResult(command.Id).ToApiResult();
        }
    }
}
