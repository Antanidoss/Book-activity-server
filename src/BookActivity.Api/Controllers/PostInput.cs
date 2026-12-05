namespace BookActivity.Api.Controllers;

public sealed record PostInput(string Content, Guid? BookId, Guid[] BookIds);
