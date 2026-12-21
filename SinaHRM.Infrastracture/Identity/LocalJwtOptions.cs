namespace SinaHRM.Infrastracture.Identity;

public sealed class LocalJwtOptions
{
    public const string SectionName = "LocalJwt";

    public string Issuer { get; set; } = "SinaHRM";
    public string Audience { get; set; } = "SinaHRM.WebAPI";
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 30;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Issuer))
        {
            throw new InvalidOperationException("LocalJwt:Issuer must be configured.");
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException("LocalJwt:Audience must be configured.");
        }

        if (string.IsNullOrWhiteSpace(SigningKey) ||
            System.Text.Encoding.UTF8.GetByteCount(SigningKey) < 32)
        {
            throw new InvalidOperationException(
                "LocalJwt:SigningKey must contain at least 32 UTF-8 bytes for HS256.");
        }

        if (AccessTokenMinutes <= 0)
        {
            throw new InvalidOperationException("LocalJwt:AccessTokenMinutes must be greater than zero.");
        }
    }
}
