using System.Collections.Generic;

namespace BookActivity.Domain.Commands.Feed;

public sealed record PostCommentPage(IReadOnlyList<PostCommentItem> Items, int TotalCount, PostCommentItem Focused);
