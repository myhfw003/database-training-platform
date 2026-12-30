using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dtp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RecoverableSandboxSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "engine",
                table: "attempt_containers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "password_cipher",
                table: "attempt_containers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "port",
                table: "attempt_containers",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "engine",
                table: "attempt_containers");

            migrationBuilder.DropColumn(
                name: "password_cipher",
                table: "attempt_containers");

            migrationBuilder.DropColumn(
                name: "port",
                table: "attempt_containers");
        }
    }
}
