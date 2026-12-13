using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SinaHRM.Domain.Entities;

namespace SinaHRM.Infrastracture.Data.Sql.Configurations;

public sealed class EmploymentContractRejectionConfig : IEntityTypeConfiguration<EmploymentContractRejection>
{
    public void Configure(EntityTypeBuilder<EmploymentContractRejection> builder)
    {
        builder.ToTable("EmploymentContractRejections", "Contract", table =>
        {
            table.HasCheckConstraint(
                "CK_EmploymentContractRejections_OtherReasonText",
                "([OtherReasonText] IS NULL OR LEN(LTRIM(RTRIM([OtherReasonText]))) > 0)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.CreatedAt).IsRequired().HasDefaultValueSql("SYSDATETIME()");
        builder.Property(x => x.OtherReasonText).HasMaxLength(2000);
        builder.Property(x => x.WorkflowInstanceId).IsRequired();
        builder.Property(x => x.ActionRequestId);
        builder.Property(x => x.WorkflowTaskId);
        builder.Property(x => x.RequestedByUserId);
        builder.Property(x => x.RequestedAtUtc);
        builder.Property(x => x.RejectedAtUtc);
        builder.Property(x => x.RejectedByUserId);

        builder.HasIndex(x => x.EmploymentContractId).IsUnique();
        builder.HasIndex(x => x.WorkflowInstanceId);

        builder.HasOne(x => x.EmploymentContract)
            .WithMany()
            .HasForeignKey(x => x.EmploymentContractId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.RejectionReason)
            .WithMany(x => x.Rejections)
            .HasForeignKey(x => x.RejectionReasonId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}