using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dtp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PackageReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "reviewed_at",
                table: "task_versions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "reviewed_by",
                table: "task_versions",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_task_versions_reviewed_by",
                table: "task_versions",
                column: "reviewed_by");

            migrationBuilder.AddForeignKey(
                name: "FK_task_versions_users_reviewed_by",
                table: "task_versions",
                column: "reviewed_by",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_task_versions_users_reviewed_by",
                table: "task_versions");

            migrationBuilder.DropIndex(
                name: "IX_task_versions_reviewed_by",
                table: "task_versions");

            migrationBuilder.DropColumn(
                name: "reviewed_at",
                table: "task_versions");

            migrationBuilder.DropColumn(
                name: "reviewed_by",
                table: "task_versions");
        }
    }
}
