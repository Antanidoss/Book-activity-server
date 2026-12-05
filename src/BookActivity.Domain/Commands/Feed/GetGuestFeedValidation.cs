using System;
using FluentValidation;

namespace BookActivity.Domain.Commands.Feed;

public sealed class GetGuestFeedValidation : AbstractValidator<GetGuestFeed>
{
    public GetGuestFeedValidation()
    {
        RuleFor(request => request).Must(request =>
            request.Before.HasValue == request.AfterId.HasValue &&
            (!request.Before.HasValue || (request.Before.Value.Kind == DateTimeKind.Utc &&
                (request.AfterType == FeedItemTypes.Post || request.AfterType == FeedItemTypes.Quote ||
                 request.AfterType == FeedItemTypes.Review))));
    }
}
