using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Auth;

public class RegisterHandler(IApplicationDbContext db, IPasswordHasher hasher, TokenIssuer tokens, RegistrationOptions options)
{
    public async Task<AuthResponse> Handle(RegisterRequest r, CancellationToken ct)
    {
        if (!options.Open) throw new RegistrationClosedException();
        if (options.InviteRequired && !CodeMatches(r.InviteCode, options.InviteCode!))
            throw new RegistrationClosedException(); // same error as "closed" so the code can't be probed

        var email = r.Email?.Trim().ToLowerInvariant() ?? "";
        if (!email.Contains('@')) throw new ValidationException("อีเมลไม่ถูกต้อง");
        if (string.IsNullOrEmpty(r.Password) || r.Password.Length < 8)
            throw new ValidationException("รหัสผ่านต้องยาวอย่างน้อย 8 ตัวอักษร");
        if (await UserLookup.ByEmail(db, email, ct) is not null) throw new EmailAlreadyRegisteredException();

        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Email = email,
            PasswordHash = hasher.Hash(r.Password),
            DisplayName = string.IsNullOrWhiteSpace(r.DisplayName) ? email : r.DisplayName.Trim(),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Users.Add(user);
        return await tokens.Issue(user, null, ct);
    }

    // Hash both sides so the comparison is fixed-length and constant-time.
    private static bool CodeMatches(string? given, string expected) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(given ?? "")),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}

public class LoginHandler(IApplicationDbContext db, IPasswordHasher hasher, TokenIssuer tokens)
{
    public async Task<AuthResponse> Handle(LoginRequest r, CancellationToken ct)
    {
        var user = await UserLookup.ByEmail(db, r.Email ?? "", ct);
        if (user is null || !hasher.Verify(r.Password ?? "", user.PasswordHash))
            throw new InvalidCredentialsException();
        return await tokens.Issue(user, null, ct);
    }
}

public class RefreshHandler(IApplicationDbContext db, TokenIssuer tokens)
{
    public async Task<AuthResponse> Handle(RefreshRequest r, CancellationToken ct)
    {
        var hash = TokenIssuer.HashToken(r.RefreshToken ?? "");
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
            ?? throw new InvalidRefreshTokenException();

        if (token.RevokedAt is not null)
        {
            // A rotated token was presented again: treat as theft and revoke the whole chain.
            var live = await db.RefreshTokens
                .Where(t => t.UserId == token.UserId && t.RevokedAt == null).ToListAsync(ct);
            foreach (var t in live) t.RevokedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            throw new InvalidRefreshTokenException();
        }
        if (token.ExpiresAt < DateTimeOffset.UtcNow) throw new InvalidRefreshTokenException();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId, ct)
            ?? throw new InvalidRefreshTokenException();
        return await tokens.Issue(user, token, ct);
    }
}

public class GetMeHandler(IApplicationDbContext db, ICurrentUserService current)
{
    public async Task<MeResponse> Handle(CancellationToken ct)
    {
        var id = current.UserId ?? throw new InvalidCredentialsException();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("User not found.");
        return new MeResponse(u.Id, u.Email, u.DisplayName, u.BaseCurrency);
    }
}
