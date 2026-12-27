using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using SinaHRM.WebAPI.Authorization;
using Xunit;

namespace SinaHRM.Tests.Identity;

public sealed class SinaAuthorizationPoliciesTests
{
    [Theory]
    [InlineData(SinaAuthorizationPolicies.PersonnelReadAll)]
    [InlineData(SinaAuthorizationPolicies.ContractReadAll)]
    [InlineData(SinaAuthorizationPolicies.ContractCreate)]
    [InlineData(SinaAuthorizationPolicies.ContractTemplateManage)]
    [InlineData(SinaAuthorizationPolicies.HrContractKpiRead)]
    public async Task HrPolicies_AllowHrManagerAndSystemAdmin(string policyName)
    {
        var policy = await GetPolicyAsync(policyName);
        var roles = Assert.Single(policy.Requirements.OfType<RolesAuthorizationRequirement>())
            .AllowedRoles;

        Assert.Contains(SinaRoles.HRManager, roles);
        Assert.Contains(SinaRoles.SystemAdmin, roles);
        Assert.DoesNotContain(SinaRoles.Employee, roles);
    }

    [Theory]
    [InlineData(SinaAuthorizationPolicies.UserAccountManage)]
    [InlineData(SinaAuthorizationPolicies.RoleManage)]
    [InlineData(SinaAuthorizationPolicies.SystemConfigurationManage)]
    public async Task SystemPolicies_AllowOnlySystemAdmin(string policyName)
    {
        var policy = await GetPolicyAsync(policyName);
        var roles = Assert.Single(policy.Requirements.OfType<RolesAuthorizationRequirement>())
            .AllowedRoles;

        Assert.Equal([SinaRoles.SystemAdmin], roles);
    }

    [Theory]
    [InlineData(SinaAuthorizationPolicies.ContractReadOwn)]
    [InlineData(SinaAuthorizationPolicies.ContractSignOwn)]
    public async Task OwnContractPolicies_RequireEmployeeOrSystemAdmin(string policyName)
    {
        var policy = await GetPolicyAsync(policyName);
        var roles = Assert.Single(policy.Requirements.OfType<RolesAuthorizationRequirement>())
            .AllowedRoles;

        Assert.Contains(SinaRoles.Employee, roles);
        Assert.Contains(SinaRoles.SystemAdmin, roles);
        Assert.DoesNotContain(SinaRoles.HRManager, roles);
    }

    private static async Task<AuthorizationPolicy> GetPolicyAsync(string policyName)
    {
        var services = new ServiceCollection();
        services.AddSinaAuthorization();

        await using var provider = services.BuildServiceProvider();
        var policyProvider = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        return await policyProvider.GetPolicyAsync(policyName)
            ?? throw new InvalidOperationException($"Policy '{policyName}' was not registered.");
    }
}
