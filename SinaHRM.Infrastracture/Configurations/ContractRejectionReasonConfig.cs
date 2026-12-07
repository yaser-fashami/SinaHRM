using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SinaHRM.Domain.Entities;

namespace SinaHRM.Infrastracture.Data.Sql.Configurations;

public sealed class ContractRejectionReasonConfig : IEntityTypeConfiguration<ContractRejectionReason>
{
    public void Configure(EntityTypeBuilder<ContractRejectionReason> builder)
    {
        builder.ToTable("ContractRejectionReasons", "Contract");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.CreatedAt).IsRequired().HasDefaultValueSql("SYSDATETIME()");
        builder.Property(x => x.Code).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Title).HasMaxLength(250).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.IsOther).IsRequired();
        builder.Property(x => x.DisplayOrder).IsRequired();
        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => x.IsOther).IsUnique().HasFilter("[IsOther] = 1");
    }
}