using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using EntityFramework.Exceptions.SqlServer;
using SinaHRM.Infrastracture.Data.Sql.Configurations;
using SinaHRM.Infrastracture.Identity;
using SinaHRM.Domain.Entities;

namespace SinaHRM.Infrastracture;

public class SinaHRMDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public SinaHRMDbContext(DbContextOptions options) : base(options)
    {
            
    }

    #region Basic
    public DbSet<Employee> Emploies { get; set; }
    public DbSet<Profession> Professions { get; set; }
    public DbSet<Membership> Memberships { get; set; }
    public DbSet<JobLocation> JobLocations { get; set; }
    public DbSet<Department> Departments { get; set; }
    public DbSet<EmployeePhoto> EmployeePhotos { get; set; }
    #endregion

    #region Contract
    public DbSet<EmploymentContractTemplate> EmploymentContractTemplates { get; set; }
    public DbSet<EmploymentContractTemplateVersion> EmploymentContractTemplateVersions { get; set; }
    public DbSet<EmploymentContract> EmploymentContracts { get; set; }
    public DbSet<FinancialItemDefinition> FinancialItemDefinitions { get; set; }
    public DbSet<EmploymentContractFinancialItem> EmploymentContractFinancialItems { get; set; }
    public DbSet<FinancialItemCoefficient> FinancialItemCoefficients { get; set; }
    public DbSet<WorkflowInboxMessage> WorkflowInboxMessages { get; set; }
    public DbSet<ContractRejectionReason> ContractRejectionReasons { get; set; }
    public DbSet<EmploymentContractRejection> EmploymentContractRejections { get; set; }
    #endregion

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.UseExceptionProcessor();
        optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        ConfigureIdentityModel(modelBuilder);

        modelBuilder.ApplyConfiguration(new EmployeeConfig());
        modelBuilder.ApplyConfiguration(new ProfessionConfig());
        modelBuilder.ApplyConfiguration(new MembershipConfig());
        modelBuilder.ApplyConfiguration(new JobLocationConfig());
        modelBuilder.ApplyConfiguration(new DepartmentConfig());
        modelBuilder.ApplyConfiguration(new EmployeePhotoConfig());
        modelBuilder.ApplyConfiguration(new EmploymentContractTemplateConfig());
        modelBuilder.ApplyConfiguration(new EmploymentContractTemplateVersionConfig());
        modelBuilder.ApplyConfiguration(new EmploymentContractConfig());
        modelBuilder.ApplyConfiguration(new FinancialItemDefinitionConfig());
        modelBuilder.ApplyConfiguration(new EmploymentContractFinancialItemConfig());
        modelBuilder.ApplyConfiguration(new FinancialItemCoefficientConfig());
        modelBuilder.ApplyConfiguration(new WorkflowInboxMessageConfig());
        modelBuilder.ApplyConfiguration(new ContractRejectionReasonConfig());
        modelBuilder.ApplyConfiguration(new EmploymentContractRejectionConfig());
    }

    private static void ConfigureIdentityModel(ModelBuilder modelBuilder)
    {
        // Keep ASP.NET Core Identity tables in the dedicated Auth schema.
        modelBuilder.Entity<ApplicationUser>().ToTable("AspNetUsers", "Auth");
        modelBuilder.Entity<IdentityRole<Guid>>().ToTable("AspNetRoles", "Auth");
        modelBuilder.Entity<IdentityUserRole<Guid>>().ToTable("AspNetUserRoles", "Auth");
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("AspNetUserClaims", "Auth");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("AspNetUserLogins", "Auth");
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("AspNetRoleClaims", "Auth");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("AspNetUserTokens", "Auth");

        // Keep composite key sizes within SQL Server index key limits.
        modelBuilder.Entity<IdentityUserLogin<Guid>>()
            .Property(login => login.LoginProvider)
            .HasMaxLength(256);

        modelBuilder.Entity<IdentityUserLogin<Guid>>()
            .Property(login => login.ProviderKey)
            .HasMaxLength(128);

        modelBuilder.Entity<IdentityUserToken<Guid>>()
            .Property(token => token.LoginProvider)
            .HasMaxLength(128);

        modelBuilder.Entity<IdentityUserToken<Guid>>()
            .Property(token => token.Name)
            .HasMaxLength(128);

        // A user account may optionally be linked to one employee.
        modelBuilder.Entity<ApplicationUser>()
            .HasOne<Employee>()
            .WithOne()
            .HasForeignKey<ApplicationUser>(user => user.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ApplicationUser>()
            .Property(user => user.MustChangePassword)
            .HasDefaultValue(false);

        modelBuilder.Entity<ApplicationUser>()
            .Property(user => user.IsSystemBootstrapAccount)
            .HasDefaultValue(false);

        modelBuilder.Entity<ApplicationUser>()
            .HasIndex(user => user.IsSystemBootstrapAccount)
            .IsUnique()
            .HasFilter("[IsSystemBootstrapAccount] = 1");

        modelBuilder.Entity<ApplicationUser>()
            .HasIndex(user => user.EmployeeId)
            .IsUnique()
            .HasFilter("[EmployeeId] IS NOT NULL");
    }
}
