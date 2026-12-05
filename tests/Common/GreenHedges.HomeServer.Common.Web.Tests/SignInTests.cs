using System.Security.Claims;
using Microsoft.Extensions.Logging;
using GreenHedges.HomeServer.Common.Web.Auth;

namespace GreenHedges.HomeServer.Common.Web.Tests;

public class SignInTests
{
    private static readonly AllowedUsers List = AllowedUsers.FromSetting("me@example.com");

    private static ClaimsPrincipal User(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    private static (LogLevel, string) Logged(ClaimsPrincipal? user)
    {
        var logger = new ListLogger();
        SignIn.LogSignIn(logger, List, user);
        return Assert.Single(logger.Entries);
    }

    [Fact]
    public void An_allowed_sign_in_is_logged_by_user_id_only()
    {
        var (level, message) = Logged(User(("sub", "auth0|123"), ("email", "me@example.com"), ("email_verified", "true")));
        Assert.Equal((LogLevel.Information, "Signed in: auth0|123"), (level, message));
    }

    [Theory]
    [InlineData("stranger@example.com", "true", "email not on the allowed list")]
    [InlineData("me@example.com", "false", "email not verified")]
    [InlineData(null, "true", "no email address")]
    public void A_refused_sign_in_is_a_warning_with_the_reason_but_not_the_email(string? email, string verified, string reason)
    {
        var claims = new List<(string, string)> { ("sub", "auth0|456"), ("email_verified", verified) };
        if (email is not null) claims.Add(("email", email));

        var (level, message) = Logged(User([.. claims]));

        Assert.Equal((LogLevel.Warning, $"Sign-in refused for auth0|456: {reason}"), (level, message));
        Assert.DoesNotContain("@", message);   // logs may leave the app
    }

    [Fact]
    public void A_sign_in_without_a_user_is_refused() =>
        Assert.Equal((LogLevel.Warning, "Sign-in refused for unknown: no user"), Logged(null));
}
