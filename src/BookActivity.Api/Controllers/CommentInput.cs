namespace BookActivity.Api.Controllers;

public sealed record CommentInput(Guid? ParentId, string Text);
