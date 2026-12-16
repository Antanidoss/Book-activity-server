namespace BookActivity.Shared.Models;

public enum ApiErrorCode
{
    DuplicateAccount = 1001,
    InvalidCredentials = 1002,
    ExternalLoginFailed = 1003,
    ExternalAccountNeedsLink = 1004,
    DuplicateNickname = 1005,
    InvalidNickname = 1006,
    InvalidRecoveryEmail = 1007,
    InvalidPasswordResetLink = 1008,
    InvalidNewPassword = 1009,
    InvalidEmailCode = 1010,
    EmailCodeCooldown = 1011,
    EmailDeliveryFailed = 1012,
    RecentLoginRequired = 1013,
    ExternalEmailRequired = 1014,
    EmailUnchanged = 1015,
    InvalidFeaturedAchievements = 4010,
    InvalidPaperPages = 4101,
    PaperBookConflict = 4102,
    PaperBookNotFound = 4103,
    InvalidBookRequest = 4020,
    BookRequestClosed = 4021,
    RequestedBookMissing = 4022,
    InvalidRequestedBook = 4023,
    RequestedTitleAlreadyExists = 4024,
    InvalidCatalogRatingRange = 4030
}
