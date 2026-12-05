using System.Security.Claims;

namespace GreenHedges.HomeServer.Common.Web.Auth;

/// <summary>
/// The email addresses allowed to use the app. Signing in to Auth0 isn't enough on its own:
/// the account's email must be verified and on this list.
/// </summary>
public class AllowedUsers(IEnumerable<string> emails)
{
    public const string PolicyName = "AllowedUser";

    private readonly HashSet<string> _emails = new(emails, StringComparer.OrdinalIgnoreCase);

    public int Count => _emails.Count;

    /// <summary>Parses a setting such as <c>"me@example.com; you@example.com"</c> (commas work too).</summary>
    public static AllowedUsers FromSetting(string setting) =>
        new(setting.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static string? Email(ClaimsPrincipal user) =>
        user.FindFirst(ClaimTypes.Email)?.Value ?? user.FindFirst("email")?.Value;

    public static bool EmailVerified(ClaimsPrincipal user) =>
        string.Equals(user.FindFirst("email_verified")?.Value, "true", StringComparison.OrdinalIgnoreCase);

    public bool IsAllowed(ClaimsPrincipal user) => WhyNotAllowed(user) is null;

    /// <summary>Why <paramref name="user"/> isn't allowed in, for the logs (never the email itself); null if they are.</summary>
    public string? WhyNotAllowed(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated != true ? "not signed in"
        : Email(user) is not { } email ? "no email address"
        : !EmailVerified(user) ? "email not verified"
        : !_emails.Contains(email) ? "email not on the allowed list"
        : null;
}
