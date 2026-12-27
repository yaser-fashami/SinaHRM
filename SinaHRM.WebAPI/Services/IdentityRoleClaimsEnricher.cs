using System.Security.Claims;

namespace SinaHRM.WebAPI.Services;

/// <summary>
/// Replaces token-supplied role claims with roles loaded from SinaHRM Identity.
/// </summary>
public static class IdentityRoleClaimsEnricher
{
    public static void ReplaceWithInternalRoles(
        ClaimsPrincipal principal,
        IEnumerable<string> internalRoles)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(internalRoles);

        var authenticatedIdentity = principal.Identities
            .FirstOrDefault(identity => identity.IsAuthenticated);

        if (authenticatedIdentity is null)
        {
            throw new InvalidOperationException(
                "An authenticated claims identity is required to apply internal roles.");
        }

        foreach (var identity in principal.Identities)
        {
            var suppliedRoleClaims = identity.Claims
                .Where(claim =>
                    string.Equals(claim.Type, identity.RoleClaimType, StringComparison.Ordinal) ||
                    string.Equals(claim.Type, ClaimTypes.Role, StringComparison.Ordinal))
                .ToArray();

            foreach (var claim in suppliedRoleClaims)
            {
                identity.RemoveClaim(claim);
            }
        }

        foreach (var role in internalRoles
                     .Where(role => !string.IsNullOrWhiteSpace(role))
                     .Distinct(StringComparer.Ordinal))
        {
            authenticatedIdentity.AddClaim(
                new Claim(authenticatedIdentity.RoleClaimType, role));
        }
    }
}
