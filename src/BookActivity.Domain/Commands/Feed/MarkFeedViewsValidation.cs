using System;
using System.Linq;
using FluentValidation;

namespace BookActivity.Domain.Commands.Feed;

public sealed class MarkFeedViewsValidation : AbstractValidator<MarkFeedViews>
{
    public MarkFeedViewsValidation()
    {
        RuleFor(request => request.Items).Must(items => items != null && items.Length <= 100 &&
            items.All(item => item != null && item.Id != Guid.Empty &&
                (item.Type == FeedItemTypes.Post || item.Type == FeedItemTypes.Quote ||
                 item.Type == FeedItemTypes.Review)));
    }
}
