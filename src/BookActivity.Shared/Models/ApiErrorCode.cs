namespace BookActivity.Shared.Models;

public enum ApiErrorCode
{
    DuplicateAccount = 1001,
    InvalidCredentials = 1002,
    ExternalLoginFailed = 1003,
    ExternalAccountNeedsLink = 1004,
    DuplicateNickname = 1005,
    InvalidNickname = 1006,
    InvalidFeaturedAchievements = 4010
}
