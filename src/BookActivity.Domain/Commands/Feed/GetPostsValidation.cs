using System;
using FluentValidation;

namespace BookActivity.Domain.Commands.Feed;

public sealed class GetPostsValidation : AbstractValidator<GetPosts>
{
    public GetPostsValidation()
    {
        RuleFor(request => request.Take).InclusiveBetween(1, GetPosts.MaxTake);
        RuleFor(request => request).Must(request =>
            request.Before.HasValue == request.AfterId.HasValue &&
            (!request.Before.HasValue || request.Before.Value.Kind == DateTimeKind.Utc));
    }
}
