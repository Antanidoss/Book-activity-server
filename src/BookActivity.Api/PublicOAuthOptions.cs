using Microsoft.AspNetCore.Authentication.OAuth;

namespace BookActivity.Api;

public sealed class PublicOAuthOptions : OAuthOptions
{
    public string PublicCallback
    {
        get; set;
    }
}
