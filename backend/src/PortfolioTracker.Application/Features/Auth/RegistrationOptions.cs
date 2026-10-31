namespace PortfolioTracker.Application.Features.Auth;

/// <summary>
/// Bound from the "Auth" config section. An invite code, when set, is required to register
/// (and is how the owner creates the first account on a closed instance); without one,
/// AllowRegistration=false closes sign-up entirely.
/// </summary>
public class RegistrationOptions
{
    public bool AllowRegistration { get; set; } = true;
    public string? InviteCode { get; set; }

    public bool InviteRequired => !string.IsNullOrEmpty(InviteCode);
    public bool Open => InviteRequired || AllowRegistration;
}
