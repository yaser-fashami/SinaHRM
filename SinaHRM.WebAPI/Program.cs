using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using SinaHRM.Application.Abstractions;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.ContractManagement.Interfaces;
using SinaHRM.Application.ContractManagement.Services;
using SinaHRM.Application.Identity.Interfaces;
using SinaHRM.Application.Integrations.WorkflowEngine.Services;
using SinaHRM.Application.Integrations.WorkflowEngine.Interfaces;
using SinaHRM.Infrastracture.Data.Sql.Integrations.WorkflowEngine;
using SinaHRM.Infrastracture;
using SinaHRM.Infrastracture.Identity;
using SinaHRM.Infrastracture.Data.Sql.Repositories;
using SinaHRM.WebAPI.BackgroundServices;
using SinaHRM.WebAPI.Services;
using SinaHRM.WebAPI.Authorization;

const string KeycloakScheme = "Keycloak";
const string LocalJwtScheme = "LocalJwt";
const string BearerPolicyScheme = JwtBearerDefaults.AuthenticationScheme;

var builder = WebApplication.CreateBuilder(args);
string conStr = string.Empty;
if (builder.Environment.IsDevelopment())
{
    conStr = builder.Configuration.GetConnectionString("DevelopmentConnection");
}
else
{
    conStr = builder.Configuration.GetConnectionString("SinaHRMDbContextConnection");
}

builder.Services.AddDbContext<SinaHRMDbContext>(c => c.UseSqlServer(conStr, c => c.UseCompatibilityLevel(110)));

builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<SinaHRMDbContext>()
    .AddSignInManager();

builder.Services.Replace(
    ServiceDescriptor.Scoped<IPasswordValidator<ApplicationUser>, NationalCodeInitialPasswordValidator>());

builder.Services
    .AddOptions<LocalJwtOptions>()
    .Bind(builder.Configuration.GetSection(LocalJwtOptions.SectionName))
    .Validate(options =>
    {
        try
        {
            options.Validate();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }, "Local JWT configuration is invalid.")
    .ValidateOnStart();

var localJwtOptions = builder.Configuration
    .GetSection(LocalJwtOptions.SectionName)
    .Get<LocalJwtOptions>() ?? new LocalJwtOptions();
localJwtOptions.Validate();

var localSigningKey = new SymmetricSecurityKey(
    Encoding.UTF8.GetBytes(localJwtOptions.SigningKey));

var keycloakServerUrl = builder.Configuration["Keycloak:AuthServerUrl"]?.TrimEnd('/');
var keycloakRealm = builder.Configuration["Keycloak:Realm"]?.Trim('/');
var keycloakAudience = builder.Configuration["Keycloak:Audience"];
var personnelNumberClaimType = builder.Configuration["Keycloak:PersonnelNumberClaim"];

if (!Uri.TryCreate(keycloakServerUrl, UriKind.Absolute, out var keycloakServerUri) ||
    (keycloakServerUri.Scheme != Uri.UriSchemeHttps && !builder.Environment.IsDevelopment()) ||
    string.IsNullOrWhiteSpace(keycloakRealm) ||
    string.IsNullOrWhiteSpace(keycloakAudience) ||
    string.IsNullOrWhiteSpace(personnelNumberClaimType))
{
    throw new InvalidOperationException(
        "Keycloak configuration is incomplete. Configure AuthServerUrl, Realm, Audience and PersonnelNumberClaim. HTTPS is required outside Development.");
}

var keycloakAuthority = $"{keycloakServerUri.ToString().TrimEnd('/')}/realms/{keycloakRealm}";

builder.Services.AddControllers();
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = BearerPolicyScheme;
        options.DefaultChallengeScheme = BearerPolicyScheme;
    })
    .AddPolicyScheme(BearerPolicyScheme, "Keycloak or SinaHRM JWT", options =>
    {
        options.ForwardDefaultSelector = context =>
        {
            var authorization = context.Request.Headers.Authorization.ToString();
            if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authorization["Bearer ".Length..].Trim();
                if (new JwtSecurityTokenHandler().CanReadToken(token))
                {
                    try
                    {
                        var issuer = new JwtSecurityTokenHandler().ReadJwtToken(token).Issuer;
                        if (string.Equals(issuer, localJwtOptions.Issuer, StringComparison.Ordinal))
                        {
                            return LocalJwtScheme;
                        }
                    }
                    catch (ArgumentException)
                    {
                        // An unreadable token is sent to Keycloak validation and rejected there.
                    }
                }
            }

            return KeycloakScheme;
        };
    })
    .AddJwtBearer(KeycloakScheme, options =>
    {
        options.Authority = keycloakAuthority;
        options.Audience = keycloakAudience;
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidAudience = keycloakAudience,
            NameClaimType = "preferred_username",
            RoleClaimType = "role"
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var issuer = context.SecurityToken?.Issuer;
                var subject = context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

                if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
                {
                    context.Fail("The Keycloak token does not contain a valid issuer and subject.");
                    return;
                }

                var personnelCode = context.Principal?
                    .FindFirst(personnelNumberClaimType)?.Value;

                if (string.IsNullOrWhiteSpace(personnelCode))
                {
                    context.Fail("The Keycloak token does not contain the configured personnel-number claim.");
                    return;
                }

                var userAccountService = context.HttpContext.RequestServices
                    .GetRequiredService<IUserAccountService>();
                var provisionResult = await userAccountService.ProvisionFromKeycloakAsync(
                    personnelCode,
                    issuer,
                    subject,
                    context.HttpContext.RequestAborted);

                if (provisionResult.IsFailure)
                {
                    context.Fail("The Keycloak identity could not be provisioned for SinaHRM access.");
                    return;
                }

                if (context.Principal?.Identity is not System.Security.Claims.ClaimsIdentity identity)
                {
                    context.Fail("The authenticated principal cannot be mapped to a SinaHRM account.");
                    return;
                }

                identity.AddClaim(new System.Security.Claims.Claim(
                    "sina_user_id",
                    provisionResult.Value.Id.ToString()));

                var rolesResult = await userAccountService.GetInternalRolesAsync(
                    provisionResult.Value.Id,
                    context.HttpContext.RequestAborted);

                if (rolesResult.IsFailure)
                {
                    context.Fail("The SinaHRM account is not eligible for authorization.");
                    return;
                }

                IdentityRoleClaimsEnricher.ReplaceWithInternalRoles(
                    context.Principal,
                    rolesResult.Value);

                IdentityRoleClaimsEnricher.ReplaceWithInternalEmployeeId(
                    context.Principal,
                    provisionResult.Value.EmployeeId);
            }
        };
    })
    .AddJwtBearer(LocalJwtScheme, options =>
    {
        options.RequireHttpsMetadata = false;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = localJwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = localJwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = localSigningKey,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "preferred_username",
            RoleClaimType = "role"
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userIdValue = context.Principal?
                    .FindFirst("sina_user_id")?.Value;

                if (!Guid.TryParse(userIdValue, out var userId))
                {
                    context.Fail("The local JWT does not contain a valid SinaHRM user identifier.");
                    return;
                }

                if (context.Principal is null)
                {
                    context.Fail("The local JWT principal is missing.");
                    return;
                }

                var userAccountService = context.HttpContext.RequestServices
                    .GetRequiredService<IUserAccountService>();
                var rolesResult = await userAccountService.GetInternalRolesAsync(
                    userId,
                    context.HttpContext.RequestAborted);

                if (rolesResult.IsFailure)
                {
                    context.Fail("The SinaHRM account is not eligible for authorization.");
                    return;
                }

                IdentityRoleClaimsEnricher.ReplaceWithInternalRoles(
                    context.Principal,
                    rolesResult.Value);

                var accountResult = await userAccountService.GetByIdAsync(
                    userId,
                    context.HttpContext.RequestAborted);
                if (accountResult.IsFailure)
                {
                    context.Fail("The SinaHRM account could not be resolved.");
                    return;
                }

                if (accountResult.Value.MustChangePassword &&
                    !context.HttpContext.Request.Path.StartsWithSegments(
                        "/api/v1/auth/local/change-password",
                        StringComparison.OrdinalIgnoreCase))
                {
                    context.Fail("The local account must change its password before accessing this API.");
                    return;
                }

                IdentityRoleClaimsEnricher.ReplaceWithInternalEmployeeId(
                    context.Principal,
                    accountResult.Value.EmployeeId);
            }
        };
    });

builder.Services.AddSinaAuthorization();

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new Asp.Versioning.ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = false;
    options.ReportApiVersions = true;
    options.ApiVersionReader = new UrlSegmentApiVersionReader();
})
.AddMvc()
.AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("RazorClient", policy =>
    {
        policy
            .WithOrigins("http://localhost:5062")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "SinaHRM API",
        Version = "v1"
    });
});

///IoC
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, HttpCurrentUserService>();
builder.Services.AddSingleton<IPersianDatePeriodService, PersianDatePeriodService>();
builder.Services.AddSingleton<IHtmlTemplateService, HtmlTemplateService>();
builder.Services.AddScoped<IContractManagementRepository, ContractManegementRepository>();
builder.Services.AddScoped<IContractManagementService, ContractManagementService>();
builder.Services.AddScoped<IEmploymentContractRepository, EmploymentContractRepository>();
builder.Services.AddSingleton<IPersianUserNameGenerator, PersianUserNameGenerator>();
builder.Services.AddScoped<IUserAccountService, UserAccountService>();
builder.Services.AddScoped<IdentityRoleSeeder>();
builder.Services.AddScoped<ILocalAuthenticationService, LocalAuthenticationService>();
builder.Services.AddSingleton<LocalJwtTokenService>();
builder.Services.AddScoped<IContractWorkflowService, ContractWorkflowService>();
builder.Services.AddHttpClient<IWorkflowEngineGateway, WorkflowEngineHttpClient>();
builder.Services.AddScoped<IWorkflowInboxRepository, WorkflowInboxRepository>();
builder.Services.AddScoped<IContractRejectionRepository, ContractRejectionRepository>();
builder.Services.AddScoped<ContractRejectionService>();
builder.Services.AddScoped<WorkflowInboxService>();
builder.Services.AddScoped<WorkflowInboxProcessor>();
builder.Services.AddHostedService<WorkflowInboxReaperHostedService>();
builder.Services.AddHostedService<WorkflowInboxProcessorHostedService>();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var roleSeeder = scope.ServiceProvider.GetRequiredService<IdentityRoleSeeder>();
    await roleSeeder.SeedAsync(CancellationToken.None);
}


if (app.Environment.IsDevelopment())
{
    app.UseSwagger();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint(
            "/swagger/v1/swagger.json",
            "SinaHRM API v1");
    });
}

app.UseHttpsRedirection();
app.UseCors("RazorClient");
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
