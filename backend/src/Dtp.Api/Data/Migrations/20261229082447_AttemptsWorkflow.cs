using System;
using System.Text.Json;
using Dtp.Api.Data;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Dtp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AttemptsWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .Annotation("Npgsql:Enum:audit_source", "sql_workbench,terminal,generator,evaluator,platform")
                .Annotation("Npgsql:Enum:check_status", "met,unmet,error")
                .Annotation("Npgsql:Enum:container_role", "primary,master,replica,source,target,standby")
                .Annotation("Npgsql:Enum:job_status", "pending,leased,done,failed,cancelled")
                .Annotation("Npgsql:Enum:job_type", "provision,evaluate,destroy,rebuild_replica")
                .Annotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated")
                .OldAnnotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .OldAnnotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated");

            migrationBuilder.AddColumn<bool>(
                name: "evaluation_dirty",
                table: "attempts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "attempt_containers",
                columns: table => new
                {
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    role = table.Column<ContainerRole>(type: "container_role", nullable: false),
                    container_name = table.Column<string>(type: "text", nullable: false),
                    container_id = table.Column<string>(type: "text", nullable: false),
                    network_name = table.Column<string>(type: "text", nullable: false),
                    published_port = table.Column<int>(type: "integer", nullable: true),
                    state = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempt_containers", x => new { x.attempt_id, x.role });
                    table.ForeignKey(
                        name: "FK_attempt_containers_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "attempt_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    from_status = table.Column<AttemptStatus>(type: "attempt_status", nullable: true),
                    to_status = table.Column<AttemptStatus>(type: "attempt_status", nullable: true),
                    actor = table.Column<string>(type: "text", nullable: false),
                    actor_user_id = table.Column<long>(type: "bigint", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: false),
                    detail = table.Column<JsonDocument>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempt_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_attempt_events_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "attempt_jobs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    job_type = table.Column<JobType>(type: "job_type", nullable: false),
                    payload = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    status = table.Column<JobStatus>(type: "job_status", nullable: false),
                    priority = table.Column<short>(type: "smallint", nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    max_attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 3),
                    leased_by = table.Column<string>(type: "text", nullable: true),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempt_jobs", x => x.id);
                    table.CheckConstraint("ck_attempt_jobs_attempt_count", "attempt_count >= 0 AND attempt_count <= max_attempts");
                    table.CheckConstraint("ck_attempt_jobs_payload_jsonb", "jsonb_typeof(payload) = 'object'");
                    table.ForeignKey(
                        name: "FK_attempt_jobs_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "checkpoint_progress",
                columns: table => new
                {
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    checkpoint_id = table.Column<string>(type: "text", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<CheckStatus>(type: "check_status", nullable: false),
                    weight = table.Column<decimal>(type: "numeric", nullable: false),
                    hint_used = table.Column<bool>(type: "boolean", nullable: false),
                    contribution = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    actual = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    detail = table.Column<string>(type: "text", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    truncated = table.Column<bool>(type: "boolean", nullable: false),
                    eval_seq = table.Column<int>(type: "integer", nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checkpoint_progress", x => new { x.attempt_id, x.checkpoint_id });
                    table.ForeignKey(
                        name: "FK_checkpoint_progress_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "operation_audit",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source = table.Column<AuditSource>(type: "audit_source", nullable: false),
                    role = table.Column<ContainerRole>(type: "container_role", nullable: true),
                    text = table.Column<string>(type: "text", nullable: false),
                    exit_code = table.Column<int>(type: "integer", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    rows_affected = table.Column<int>(type: "integer", nullable: true),
                    truncated = table.Column<bool>(type: "boolean", nullable: false),
                    error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_operation_audit", x => x.id);
                    table.ForeignKey(
                        name: "FK_operation_audit_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attempt_events_attempt",
                table: "attempt_events",
                columns: new[] { "attempt_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_jobs_leased",
                table: "attempt_jobs",
                column: "lease_expires_at",
                filter: "status = 'leased'");

            migrationBuilder.CreateIndex(
                name: "ix_jobs_pending",
                table: "attempt_jobs",
                columns: new[] { "priority", "id" },
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ux_jobs_one_active",
                table: "attempt_jobs",
                columns: new[] { "attempt_id", "job_type" },
                unique: true,
                filter: "status IN ('pending','leased')");

            migrationBuilder.CreateIndex(
                name: "ix_checkpoint_progress_attempt_seq",
                table: "checkpoint_progress",
                columns: new[] { "attempt_id", "seq" });

            migrationBuilder.CreateIndex(
                name: "ix_operation_audit_attempt_seq",
                table: "operation_audit",
                columns: new[] { "attempt_id", "seq" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attempt_containers");

            migrationBuilder.DropTable(
                name: "attempt_events");

            migrationBuilder.DropTable(
                name: "attempt_jobs");

            migrationBuilder.DropTable(
                name: "checkpoint_progress");

            migrationBuilder.DropTable(
                name: "operation_audit");

            migrationBuilder.DropColumn(
                name: "evaluation_dirty",
                table: "attempts");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .Annotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated")
                .OldAnnotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .OldAnnotation("Npgsql:Enum:audit_source", "sql_workbench,terminal,generator,evaluator,platform")
                .OldAnnotation("Npgsql:Enum:check_status", "met,unmet,error")
                .OldAnnotation("Npgsql:Enum:container_role", "primary,master,replica,source,target,standby")
                .OldAnnotation("Npgsql:Enum:job_status", "pending,leased,done,failed,cancelled")
                .OldAnnotation("Npgsql:Enum:job_type", "provision,evaluate,destroy,rebuild_replica")
                .OldAnnotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated");
        }
    }
}
