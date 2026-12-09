namespace BookActivity.Api.Controllers;

public sealed record PostInput(string Title, string Preview, string Content, Guid[] BookIds, IFormFile[] Images, int? CoverIndex);
