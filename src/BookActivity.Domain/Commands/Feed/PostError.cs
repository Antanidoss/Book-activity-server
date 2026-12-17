namespace BookActivity.Domain.Commands.Feed;

public enum PostError
{
    None = 0,
    InvalidContent = 4007,
    ImageSize = 4008,
    ImageFormat = 4009,
    DamagedImage = 4011,
    ImageCount = 4012,
    Title = 4014,
    Preview = 4015,
    Books = 4016,
    ImageProcessing = 4017,
    StaleVersion = 4018,
    AccountChanged = 4031
}
