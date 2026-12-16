using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using FluentValidation.Results;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.AppUserCommands.EmailVerification;

internal sealed class EmailCodes(IDbContext db, IDataProtectionProvider protection, TimeProvider clock)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public static string Registration(string normalized) => $"register:{normalized}";

    public static string Change(AppUser user) => $"change:{user.Id}:{user.SecurityStamp}";

    public static string External(string key) => $"yandex:{key}";

    public static ValidationResult Reject(ApiErrorCode error) => new([
        new ValidationFailure(string.Empty, error.ToString()) { ErrorCode = ((int)error).ToString() }
    ]);

    private static string Id(string purpose) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(purpose)));

    private IDataProtector Protector(string id, string address) =>
        protection.CreateProtector("BookActivity.EmailCode.v1", id, address);

    public async Task<string> IssueAsync(string purpose, string address, CancellationToken ct)
    {
        var id = Id(purpose);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"email-code:{id}", ct);
        var now = clock.GetUtcNow();
        var entry = await db.EmailChallenges.FindAsync([id], ct);
        if (entry != null && entry.SentAt.AddMinutes(1) > now)
        {
            return null;
        }

        if (entry == null)
        {
            entry = new EmailChallenge { Id = id };
            db.EmailChallenges.Add(entry);
        }

        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        entry.SentAt = now;
        entry.Attempts = 0;
        entry.ProtectedCode = Protector(id, address).Protect(code);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return code;
    }

    // The caller commits failed attempts or consumes the code together with the account write.
    public async Task<bool> ConsumeAsync(string purpose, string address, string code, CancellationToken ct)
    {
        if (code?.Length != 6)
        {
            return false;
        }

        var id = Id(purpose);
        await db.AcquireLockAsync($"email-code:{id}", ct);
        var entry = await db.EmailChallenges.FindAsync([id], ct);
        if (entry == null || entry.Attempts >= 5 || entry.SentAt + Lifetime <= clock.GetUtcNow())
        {
            return false;
        }

        try
        {
            var expected = Protector(id, address).Unprotect(entry.ProtectedCode);
            if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(code)))
            {
                db.EmailChallenges.Remove(entry);
                return true;
            }
        }
        catch (CryptographicException)
        {
            // Wrong target address or a retired protection key.
        }

        entry.Attempts++;
        await db.SaveChangesAsync(ct);
        return false;
    }
}
