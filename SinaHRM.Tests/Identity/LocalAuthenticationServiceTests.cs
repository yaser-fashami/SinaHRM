using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using SinaHRM.Infrastracture.Identity;
using Xunit;

namespace SinaHRM.Tests.Identity;

public sealed class LocalAuthenticationServiceTests
{
    [Fact]
    public void CreateAccessToken_ContainsInternalUserIdAndExpectedIssuer()
    {
        var options = Options.Create(new LocalJwtOptions
        {
            Issuer = "https://sina.example",
            Audience = "SinaHRM.WebAPI",
            SigningKey = "test-signing-key-with-at-least-32-bytes",
            AccessTokenMinutes = 10
        });
        var service = new LocalJwtTokenService(options);
        var userId = Guid.NewGuid();
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = "test.user",
            IsEnabled = true
        };

        var issued = service.CreateAccessToken(user);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.Token);

        Assert.Equal("https://sina.example", jwt.Issuer);
        Assert.Contains(jwt.Audiences, audience => audience == "SinaHRM.WebAPI");
        Assert.Equal(userId.ToString(), jwt.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Sub).Value);
        Assert.Equal(userId.ToString(), jwt.Claims.Single(claim => claim.Type == "sina_user_id").Value);
        Assert.Equal("test.user", jwt.Claims.Single(claim => claim.Type == "preferred_username").Value);
        Assert.True(issued.ExpiresAtUtc > DateTime.UtcNow);
    }

    [Fact]
    public void LocalJwtOptions_RejectsSigningKeysShorterThan32Bytes()
    {
        var options = new LocalJwtOptions
        {
            Issuer = "SinaHRM",
            Audience = "SinaHRM.WebAPI",
            SigningKey = "too-short"
        };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }
}
