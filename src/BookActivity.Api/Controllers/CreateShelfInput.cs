namespace BookActivity.Api.Controllers;

public sealed record CreateShelfInput(string Name, Guid? BookId, bool? IsPublic);
