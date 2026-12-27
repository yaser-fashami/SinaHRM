using System.Security.Claims;
using SinaHRM.WebAPI.Services;
using Xunit;

namespace SinaHRM.Tests.Identity;

public sealed class IdentityRoleClaimsEnricherTests
{
    [Fact]
    public void ReplaceWithInternalRoles_RemovesTokenRolesAndAddsIdentityRoles()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim("sub", "external-subject"),
                new Claim("role", "ExternalAdmin"),
                new Claim(ClaimTypes.Role, "LegacyAdmin")
            ],
            "Bearer",
            ClaimTypes.Name,
            "role");
        var principal = new ClaimsPrincipal(identity);

        IdentityRoleClaimsEnricher.ReplaceWithInternalRoles(
            principal,
            ["Employee", "HRManager"]);

        Assert.Equal(
            ["Employee", "HRManager"],
            identity.FindAll("role").Select(claim => claim.Value).ToArray());
        Assert.True(principal.IsInRole("Employee"));
        Assert.True(principal.IsInRole("HRManager"));
        Assert.False(principal.IsInRole("ExternalAdmin"));
        Assert.False(principal.IsInRole("LegacyAdmin"));
        Assert.Equal("external-subject", principal.FindFirst("sub")?.Value);
    }

    [Fact]
    public void ReplaceWithInternalRoles_WithNoInternalRoles_RemovesAllSuppliedRoleClaims()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim("role", "ExternalAdmin"),
                new Claim(ClaimTypes.Role, "LegacyAdmin")
            ],
            "Bearer",
            ClaimTypes.Name,
            "role");
        var principal = new ClaimsPrincipal(identity);

        IdentityRoleClaimsEnricher.ReplaceWithInternalRoles(
            principal,
            Array.Empty<string>());

        Assert.Empty(identity.FindAll("role"));
        Assert.Empty(identity.FindAll(ClaimTypes.Role));
        Assert.False(principal.IsInRole("ExternalAdmin"));
        Assert.False(principal.IsInRole("LegacyAdmin"));
    }
}
