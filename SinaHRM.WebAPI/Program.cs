using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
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

// Register ASP.NET Core Identity stores and managers for local account management.
builder.Services
    .AddIdentityCore<ApplicationUser>()
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<SinaHRMDbContext>();

var keycloakServerUrl = builder.Configuration["Keycloak:AuthServerUrl"]?.TrimEnd('/');
var keycloakRealm = builder.Configuration["Keycloak:Realm"]?.Trim('/');
var keycloakAudience = builder.Configuration["Keycloak:Audience"];

if (!Uri.TryCreate(keycloakServerUrl, UriKind.Absolute, out var keycloakServerUri) ||
    (keycloakServerUri.Scheme != Uri.UriSchemeHttps && !builder.Environment.IsDevelopment()) ||
    string.IsNullOrWhiteSpace(keycloakRealm) ||
    string.IsNullOrWhiteSpace(keycloakAudience))
{
    throw new InvalidOperationException(
        "Keycloak configuration is incomplete. Configure a valid AuthServerUrl, Realm and Audience. HTTPS is required outside Development.");
}

var keycloakAuthority = $"{keycloakServerUri.ToString().TrimEnd('/')}/realms/{keycloakRealm}";

builder.Services.AddControllers();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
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
            NameClaimType = "preferred_username"
        };
    });
builder.Services.AddAuthorization();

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
builder.Services.AddSingleton<IPersianDatePeriodService, PersianDatePeriodService>();
builder.Services.AddSingleton<IHtmlTemplateService, HtmlTemplateService>();
builder.Services.AddScoped<IContractManagementRepository, ContractManegementRepository>();
builder.Services.AddScoped<IContractManagementService, ContractManagementService>();
builder.Services.AddScoped<IEmploymentContractRepository, EmploymentContractRepository>();
builder.Services.AddScoped<IUserAccountService, UserAccountService>();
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
