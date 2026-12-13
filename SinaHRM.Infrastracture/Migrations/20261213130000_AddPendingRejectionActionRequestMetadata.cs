using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SinaHRM.Infrastracture;

#nullable disable

namespace SinaHRM.Infrastracture.Data.Sql.Migrations;

[DbContext(typeof(SinaHRMDbContext))]
[Migration("20261213130000_AddPendingRejectionActionRequestMetadata")]
public partial class AddPendingRejectionActionRequestMetadata : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ActionRequestId",
            schema: "Contract",
            table: "EmploymentContractRejections",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "WorkflowTaskId",
            schema: "Contract",
            table: "EmploymentContractRejections",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RequestedByUserId",
            schema: "Contract",
            table: "EmploymentContractRejections",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RequestedAtUtc",
            schema: "Contract",
            table: "EmploymentContractRejections",
            type: "datetimeoffset",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "ActionRequestId", schema: "Contract", table: "EmploymentContractRejections");
        migrationBuilder.DropColumn(name: "WorkflowTaskId", schema: "Contract", table: "EmploymentContractRejections");
        migrationBuilder.DropColumn(name: "RequestedByUserId", schema: "Contract", table: "EmploymentContractRejections");
        migrationBuilder.DropColumn(name: "RequestedAtUtc", schema: "Contract", table: "EmploymentContractRejections");
    }
}
