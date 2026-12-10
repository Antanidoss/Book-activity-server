namespace BookActivity.Domain.Commands.Feed;

public enum PostError
{
    None = 0,
    InvalidContent = 4007,
    ImageSize = 4008,
    ImageFormat = 4009,
    ImageResolution = 4010,
    DamagedImage = 4011,
    ImageCount = 4012,
    Cover = 4013,
    Title = 4014,
    Preview = 4015,
    Books = 4016
}
