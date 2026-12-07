using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SinaHRM.Infrastracture;

#nullable disable

namespace SinaHRM.Infrastracture.Data.Sql.Migrations;

[DbContext(typeof(SinaHRMDbContext))]
[Migration("20261207120000_AddContractRejectionsAndInboxEventType")]
public partial class AddContractRejectionsAndInboxEventType : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "EventType",
            schema: "Integration",
            table: "WorkflowInboxMessages",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [EventType] = N'workflow.completed.v1'
            WHERE [EventType] IS NULL;
            """);

        migrationBuilder.AlterColumn<string>(
            name: "EventType",
            schema: "Integration",
            table: "WorkflowInboxMessages",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(100)",
            oldMaxLength: 100,
            oldNullable: true);

        migrationBuilder.EnsureSchema(name: "Contract");

        migrationBuilder.CreateTable(
            name: "ContractRejectionReasons",
            schema: "Contract",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Title = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                IsOther = table.Column<bool>(type: "bit", nullable: false),
                DisplayOrder = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIME()"),
                createdById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                ModifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ModifiedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                IsDelete = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ContractRejectionReasons", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EmploymentContractRejections",
            schema: "Contract",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                EmploymentContractId = table.Column<int>(type: "int", nullable: false),
                RejectionReasonId = table.Column<int>(type: "int", nullable: false),
                OtherReasonText = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                WorkflowInstanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RejectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RejectedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIME()"),
                createdById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                ModifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ModifiedById = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                IsDelete = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmploymentContractRejections", x => x.Id);
                table.CheckConstraint(
                    "CK_EmploymentContractRejections_OtherReasonText",
                    "([OtherReasonText] IS NULL OR LEN(LTRIM(RTRIM([OtherReasonText]))) > 0)");
                table.ForeignKey(
                    name: "FK_EmploymentContractRejections_ContractRejectionReasons_RejectionReasonId",
                    column: x => x.RejectionReasonId,
                    principalSchema: "Contract",
                    principalTable: "ContractRejectionReasons",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EmploymentContractRejections_EmploymentContracts_EmploymentContractId",
                    column: x => x.EmploymentContractId,
                    principalSchema: "Contract",
                    principalTable: "EmploymentContracts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ContractRejectionReasons_Code",
            schema: "Contract",
            table: "ContractRejectionReasons",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ContractRejectionReasons_IsOther",
            schema: "Contract",
            table: "ContractRejectionReasons",
            column: "IsOther",
            unique: true,
            filter: "[IsOther] = 1");

        migrationBuilder.CreateIndex(
            name: "IX_EmploymentContractRejections_EmploymentContractId",
            schema: "Contract",
            table: "EmploymentContractRejections",
            column: "EmploymentContractId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmploymentContractRejections_RejectionReasonId",
            schema: "Contract",
            table: "EmploymentContractRejections",
            column: "RejectionReasonId");

        migrationBuilder.CreateIndex(
            name: "IX_EmploymentContractRejections_WorkflowInstanceId",
            schema: "Contract",
            table: "EmploymentContractRejections",
            column: "WorkflowInstanceId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "EmploymentContractRejections", schema: "Contract");
        migrationBuilder.DropTable(name: "ContractRejectionReasons", schema: "Contract");
        migrationBuilder.DropColumn(name: "EventType", schema: "Integration", table: "WorkflowInboxMessages");
    }
}