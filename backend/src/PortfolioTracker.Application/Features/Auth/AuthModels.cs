namespace PortfolioTracker.Application.Features.Auth;

public record RegisterRequest(string Email, string Password, string DisplayName, string? InviteCode = null);
public record RegistrationInfo(bool Open, bool InviteRequired);
public record LoginRequest(string Email, string Password);
public record RefreshRequest(string RefreshToken);
public record AuthResponse(string AccessToken, string RefreshToken, int ExpiresInSeconds, MeResponse User);
public record MeResponse(Guid Id, string Email, string DisplayName, string BaseCurrency);
