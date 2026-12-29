using System;
using System.Text.Json;
using Dtp.Api.Data;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Dtp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class EvaluationTruthHints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .Annotation("Npgsql:Enum:audit_source", "sql_workbench,terminal,generator,evaluator,platform")
                .Annotation("Npgsql:Enum:check_status", "met,unmet,error")
                .Annotation("Npgsql:Enum:container_role", "primary,master,replica,source,target,standby")
                .Annotation("Npgsql:Enum:eval_trigger", "initial,operation,periodic,manual")
                .Annotation("Npgsql:Enum:job_status", "pending,leased,done,failed,cancelled")
                .Annotation("Npgsql:Enum:job_type", "provision,evaluate,destroy,rebuild_replica")
                .Annotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated")
                .OldAnnotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .OldAnnotation("Npgsql:Enum:audit_source", "sql_workbench,terminal,generator,evaluator,platform")
                .OldAnnotation("Npgsql:Enum:check_status", "met,unmet,error")
                .OldAnnotation("Npgsql:Enum:container_role", "primary,master,replica,source,target,standby")
                .OldAnnotation("Npgsql:Enum:job_status", "pending,leased,done,failed,cancelled")
                .OldAnnotation("Npgsql:Enum:job_type", "provision,evaluate,destroy,rebuild_replica")
                .OldAnnotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated");

            migrationBuilder.CreateTable(
                name: "attempt_truth",
                columns: table => new
                {
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    values = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempt_truth", x => x.attempt_id);
                    table.CheckConstraint("ck_attempt_truth_values_jsonb", "jsonb_typeof(values) = 'object'");
                    table.ForeignKey(
                        name: "FK_attempt_truth_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "er_models",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    model = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    is_frozen = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_er_models", x => x.id);
                    table.CheckConstraint("ck_er_models_model_jsonb", "jsonb_typeof(model) = 'object'");
                    table.ForeignKey(
                        name: "FK_er_models_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "evaluation_runs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    trigger = table.Column<EvalTrigger>(type: "eval_trigger", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    completion_after = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    changed_count = table.Column<int>(type: "integer", nullable: false),
                    partial = table.Column<bool>(type: "boolean", nullable: false),
                    error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_evaluation_runs_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "hint_usages",
                columns: table => new
                {
                    attempt_id = table.Column<long>(type: "bigint", nullable: false),
                    checkpoint_id = table.Column<string>(type: "text", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_hint_usages", x => new { x.attempt_id, x.checkpoint_id });
                    table.ForeignKey(
                        name: "FK_hint_usages_attempts_attempt_id",
                        column: x => x.attempt_id,
                        principalTable: "attempts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_er_models_attempt_version",
                table: "er_models",
                columns: new[] { "attempt_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_evaluation_runs_attempt_seq",
                table: "evaluation_runs",
                columns: new[] { "attempt_id", "seq" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attempt_truth");

            migrationBuilder.DropTable(
                name: "er_models");

            migrationBuilder.DropTable(
                name: "evaluation_runs");

            migrationBuilder.DropTable(
                name: "hint_usages");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .Annotation("Npgsql:Enum:audit_source", "sql_workbench,terminal,generator,evaluator,platform")
                .Annotation("Npgsql:Enum:check_status", "met,unmet,error")
                .Annotation("Npgsql:Enum:container_role", "primary,master,replica,source,target,standby")
                .Annotation("Npgsql:Enum:job_status", "pending,leased,done,failed,cancelled")
                .Annotation("Npgsql:Enum:job_type", "provision,evaluate,destroy,rebuild_replica")
                .Annotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated")
                .OldAnnotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .OldAnnotation("Npgsql:Enum:audit_source", "sql_workbench,terminal,generator,evaluator,platform")
                .OldAnnotation("Npgsql:Enum:check_status", "met,unmet,error")
                .OldAnnotation("Npgsql:Enum:container_role", "primary,master,replica,source,target,standby")
                .OldAnnotation("Npgsql:Enum:eval_trigger", "initial,operation,periodic,manual")
                .OldAnnotation("Npgsql:Enum:job_status", "pending,leased,done,failed,cancelled")
                .OldAnnotation("Npgsql:Enum:job_type", "provision,evaluate,destroy,rebuild_replica")
                .OldAnnotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated");
        }
    }
}
