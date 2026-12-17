namespace BookActivity.Domain.Commands.Shelves;

public enum ShelfStatus
{
    Ok,
    InvalidName,
    MissingShelf,
    LimitReached,
    InvalidOrder,
    MissingBook
}
