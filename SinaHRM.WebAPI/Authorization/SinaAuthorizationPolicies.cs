using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace SinaHRM.WebAPI.Authorization;

public static class SinaAuthorizationPolicies
{
    public const string PersonnelReadAll = "Personnel.ReadAll";
    public const string ContractReadAll = "Contract.ReadAll";
    public const string ContractReadOwn = "Contract.ReadOwn";
    public const string ContractSignOwn = "Contract.SignOwn";
    public const string ContractCreate = "Contract.Create";
    public const string ContractTemplateManage = "ContractTemplate.Manage";
    public const string HrContractKpiRead = "HRContract.KPI.Read";
    public const string UserAccountManage = "UserAccount.Manage";
    public const string RoleManage = "Role.Manage";
    public const string SystemConfigurationManage = "SystemConfiguration.Manage";

    public static IServiceCollection AddSinaAuthorization(
        this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            // SystemAdmin explicitly inherits HRManager capabilities.
            options.AddPolicy(PersonnelReadAll, policy =>
                policy.RequireRole(SinaRoles.HRManager, SinaRoles.SystemAdmin));

            options.AddPolicy(ContractReadAll, policy =>
                policy.RequireRole(SinaRoles.HRManager, SinaRoles.SystemAdmin));

            options.AddPolicy(ContractCreate, policy =>
                policy.RequireRole(SinaRoles.HRManager, SinaRoles.SystemAdmin));

            options.AddPolicy(ContractTemplateManage, policy =>
                policy.RequireRole(SinaRoles.HRManager, SinaRoles.SystemAdmin));

            options.AddPolicy(HrContractKpiRead, policy =>
                policy.RequireRole(SinaRoles.HRManager, SinaRoles.SystemAdmin));

            // These policies are intentionally defined for the later
            // resource-authorization stage; role membership alone is not enough.
            options.AddPolicy(ContractReadOwn, policy =>
                policy.RequireRole(SinaRoles.Employee, SinaRoles.SystemAdmin));

            options.AddPolicy(ContractSignOwn, policy =>
                policy.RequireRole(SinaRoles.Employee, SinaRoles.SystemAdmin));

            options.AddPolicy(UserAccountManage, policy =>
                policy.RequireRole(SinaRoles.SystemAdmin));

            options.AddPolicy(RoleManage, policy =>
                policy.RequireRole(SinaRoles.SystemAdmin));

            options.AddPolicy(SystemConfigurationManage, policy =>
                policy.RequireRole(SinaRoles.SystemAdmin));
        });

        return services;
    }
}
