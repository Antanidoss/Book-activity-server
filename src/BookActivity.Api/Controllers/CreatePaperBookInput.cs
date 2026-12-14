namespace BookActivity.Api.Controllers;

public sealed record CreatePaperBookInput(Guid BookId, int TotalPages, int CurrentPage);
