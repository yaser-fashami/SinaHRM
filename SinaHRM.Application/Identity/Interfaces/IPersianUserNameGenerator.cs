namespace SinaHRM.Application.Identity.Interfaces;

/// <summary>
/// Generates a deterministic ASCII username base from Persian or Latin names.
/// Uniqueness is handled by the account provisioning workflow.
/// </summary>
public interface IPersianUserNameGenerator
{
    /// <summary>
    /// Returns a normalized Latin username base in last-name.first-initial format,
    /// or null when either name cannot produce a usable ASCII value.
    /// </summary>
    string? Generate(string? firstName, string? lastName);
}
