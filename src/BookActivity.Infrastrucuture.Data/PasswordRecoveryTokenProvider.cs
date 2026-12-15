using BookActivity.Domain.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BookActivity.Infrastructure.Data;

public sealed class PasswordRecoveryTokenProvider(
    IDataProtectionProvider protection,
    IOptionsMonitor<DataProtectionTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AppUser>> logger)
    : DataProtectorTokenProvider<AppUser>(protection, Microsoft.Extensions.Options.Options.Create(
        options.Get(ProviderName)), logger)
{
    public const string ProviderName = "ReaderPasswordRecovery";
}
