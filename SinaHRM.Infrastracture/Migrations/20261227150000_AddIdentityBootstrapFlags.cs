using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SinaHRM.Infrastracture;

#nullable disable

namespace SinaHRM.Infrastracture.Data.Sql.Migrations;

[DbContext(typeof(SinaHRMDbContext))]
[Migration("20261227150000_AddIdentityBootstrapFlags")]
public partial class AddIdentityBootstrapFlags : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "MustChangePassword",
            schema: "Auth",
            table: "AspNetUsers",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "IsSystemBootstrapAccount",
            schema: "Auth",
            table: "AspNetUsers",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_IsSystemBootstrapAccount",
            schema: "Auth",
            table: "AspNetUsers",
            column: "IsSystemBootstrapAccount",
            unique: true,
            filter: "[IsSystemBootstrapAccount] = 1");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_AspNetUsers_IsSystemBootstrapAccount",
            schema: "Auth",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "MustChangePassword",
            schema: "Auth",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "IsSystemBootstrapAccount",
            schema: "Auth",
            table: "AspNetUsers");
    }
}
