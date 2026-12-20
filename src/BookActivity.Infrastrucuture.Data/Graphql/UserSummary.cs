namespace BookActivity.Infrastructure.Data.Graphql;

public sealed record UserSummary(int Subscribers, int Subscriptions, int Opinions, int ActiveBooks, int CompletedBooks,
    bool IsSubscribed, bool IsSubscription);
