using MediatR;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Commands.Feed;

public sealed record ValidatePostImage(IFormFile Image) : IRequest<PostError>;
