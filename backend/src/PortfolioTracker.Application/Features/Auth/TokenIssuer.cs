using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Auth;

// Shared inside the Auth slice only: Register/Login/Refresh all end by issuing a token pair.
public class TokenIssuer(IApplicationDbContext db, IJwtService jwt)
{
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);

    public static string HashToken(string raw) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));

    public async Task<AuthResponse> Issue(User user, RefreshToken? replacing, CancellationToken ct)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var entity = new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            TokenHash = HashToken(raw),
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.Add(RefreshLifetime)
        };
        db.RefreshTokens.Add(entity);
        if (replacing is not null)
        {
            replacing.RevokedAt = DateTimeOffset.UtcNow;
            replacing.ReplacedById = entity.Id;
        }
        await db.SaveChangesAsync(ct);
        return new AuthResponse(jwt.CreateAccessToken(user), raw, jwt.AccessTokenMinutes * 60,
            new MeResponse(user.Id, user.Email, user.DisplayName, user.BaseCurrency));
    }
}

public static class UserLookup
{
    public static Task<User?> ByEmail(IApplicationDbContext db, string email, CancellationToken ct)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return db.Users.FirstOrDefaultAsync(u => u.Email == normalized, ct);
    }
}
