using System.Threading;
using System.Threading.Tasks;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class ValidatePostImageHandler : IRequestHandler<ValidatePostImage, PostError>
{
    public async Task<PostError> Handle(ValidatePostImage request, CancellationToken ct) =>
        (await PostImageReader.ReadAsync(request.Image, optimize: false, ct)).Error;
}
