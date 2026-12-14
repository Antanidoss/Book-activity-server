namespace BookActivity.Api.Controllers;

public sealed record SubmitBookRequestInput(string Title, string Author, string Isbn);
