using System;
using System.Text.Json;
using Dtp.Api.Data;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Dtp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountsCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .Annotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated");

            migrationBuilder.CreateTable(
                name: "fault_catalog",
                columns: table => new
                {
                    fault_id = table.Column<string>(type: "text", nullable: false),
                    catalog_version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    executor = table.Column<string>(type: "text", nullable: false),
                    requires_file = table.Column<bool>(type: "boolean", nullable: false),
                    allowed_topologies = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    params_schema = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    default_timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fault_catalog", x => x.fault_id);
                    table.CheckConstraint("ck_fault_catalog_category", "category IN ('BIZ','OPS','MIG','REP')");
                    table.CheckConstraint("ck_fault_catalog_executor", "executor IN ('sql','container','control','replication')");
                    table.CheckConstraint("ck_fault_catalog_params_schema_jsonb", "jsonb_typeof(params_schema) = 'object'");
                });

            migrationBuilder.CreateTable(
                name: "platform_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_user_id = table.Column<long>(type: "bigint", nullable: true),
                    action = table.Column<string>(type: "text", nullable: false),
                    target_type = table.Column<string>(type: "text", nullable: true),
                    target_id = table.Column<string>(type: "text", nullable: true),
                    detail = table.Column<JsonDocument>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_platform_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "scenarios",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    slug = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    icon = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scenarios", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    username = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    is_admin = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    interests = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    refresh_token_hash = table.Column<string>(type: "text", nullable: true),
                    disabled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "attempts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    task_version_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<AttemptStatus>(type: "attempt_status", nullable: false),
                    seed = table.Column<long>(type: "bigint", nullable: false),
                    derived_params = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    is_trial_run = table.Column<bool>(type: "boolean", nullable: false),
                    completion = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    completion_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deadline_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    grace_until_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    hint_penalty = table.Column<decimal>(type: "numeric(3,2)", precision: 3, scale: 2, nullable: false),
                    queued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    provisioned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "text", nullable: true),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempts", x => x.id);
                    table.CheckConstraint("ck_attempts_completion", "completion BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_attempts_derived_params_jsonb", "jsonb_typeof(derived_params) = 'object'");
                    table.CheckConstraint("ck_attempts_hint_penalty", "hint_penalty BETWEEN 0 AND 1");
                    table.ForeignKey(
                        name: "FK_attempts_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cases",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    slug = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    symptom = table.Column<string>(type: "text", nullable: false),
                    fault_id = table.Column<string>(type: "text", nullable: false),
                    task_id = table.Column<long>(type: "bigint", nullable: true),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    published = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cases", x => x.id);
                    table.ForeignKey(
                        name: "FK_cases_fault_catalog_fault_id",
                        column: x => x.fault_id,
                        principalTable: "fault_catalog",
                        principalColumn: "fault_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "task_versions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    task_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<string>(type: "text", nullable: false),
                    state = table.Column<TaskState>(type: "task_state", nullable: false),
                    schema_version = table.Column<int>(type: "integer", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    package_object_key = table.Column<string>(type: "text", nullable: false),
                    draft_object_key = table.Column<string>(type: "text", nullable: true),
                    title = table.Column<string>(type: "text", nullable: false),
                    summary = table.Column<string>(type: "text", nullable: false),
                    difficulty = table.Column<short>(type: "smallint", nullable: false),
                    estimated_minutes = table.Column<int>(type: "integer", nullable: false),
                    db_engine = table.Column<string>(type: "text", nullable: false),
                    topology = table.Column<string>(type: "text", nullable: false),
                    tags = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    knowledge_points = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    manifest = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    checkpoint_count = table.Column<int>(type: "integer", nullable: false),
                    trial_seed = table.Column<long>(type: "bigint", nullable: false),
                    trial_result = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    trial_passed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    published_by = table.Column<long>(type: "bigint", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_versions", x => x.id);
                    table.CheckConstraint("ck_task_versions_difficulty", "difficulty BETWEEN 1 AND 5");
                    table.CheckConstraint("ck_task_versions_estimated_minutes", "estimated_minutes BETWEEN 1 AND 240");
                    table.CheckConstraint("ck_task_versions_manifest_jsonb", "jsonb_typeof(manifest) = 'object'");
                    table.ForeignKey(
                        name: "FK_task_versions_users_published_by",
                        column: x => x.published_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tasks",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    slug = table.Column<string>(type: "text", nullable: false),
                    scenario_id = table.Column<long>(type: "bigint", nullable: false),
                    author_user_id = table.Column<long>(type: "bigint", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    active_version_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tasks", x => x.id);
                    table.ForeignKey(
                        name: "FK_tasks_scenarios_scenario_id",
                        column: x => x.scenario_id,
                        principalTable: "scenarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tasks_task_versions_active_version_id",
                        column: x => x.active_version_id,
                        principalTable: "task_versions",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tasks_users_author_user_id",
                        column: x => x.author_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_attempts_task_version_id",
                table: "attempts",
                column: "task_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_user_created",
                table: "attempts",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_attempts_one_active",
                table: "attempts",
                column: "user_id",
                unique: true,
                filter: "status IN ('queued','provisioning','ready','active')");

            migrationBuilder.CreateIndex(
                name: "IX_cases_fault_id",
                table: "cases",
                column: "fault_id");

            migrationBuilder.CreateIndex(
                name: "ix_cases_seq",
                table: "cases",
                column: "seq",
                filter: "published");

            migrationBuilder.CreateIndex(
                name: "IX_cases_task_id",
                table: "cases",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ux_cases_slug",
                table: "cases",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_platform_events_target",
                table: "platform_events",
                columns: new[] { "target_type", "target_id" });

            migrationBuilder.CreateIndex(
                name: "ux_scenarios_slug",
                table: "scenarios",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_task_versions_published_by",
                table: "task_versions",
                column: "published_by");

            migrationBuilder.CreateIndex(
                name: "ux_task_versions_content_hash",
                table: "task_versions",
                column: "content_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_task_versions_task_version",
                table: "task_versions",
                columns: new[] { "task_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tasks_active_version_id",
                table: "tasks",
                column: "active_version_id");

            migrationBuilder.CreateIndex(
                name: "IX_tasks_author_user_id",
                table: "tasks",
                column: "author_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_scenario_seq",
                table: "tasks",
                columns: new[] { "scenario_id", "seq" });

            migrationBuilder.CreateIndex(
                name: "ux_tasks_slug",
                table: "tasks",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_users_username",
                table: "users",
                column: "username",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_attempts_task_versions_task_version_id",
                table: "attempts",
                column: "task_version_id",
                principalTable: "task_versions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_cases_tasks_task_id",
                table: "cases",
                column: "task_id",
                principalTable: "tasks",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_task_versions_tasks_task_id",
                table: "task_versions",
                column: "task_id",
                principalTable: "tasks",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tasks_task_versions_active_version_id",
                table: "tasks");

            migrationBuilder.DropTable(
                name: "attempts");

            migrationBuilder.DropTable(
                name: "cases");

            migrationBuilder.DropTable(
                name: "platform_events");

            migrationBuilder.DropTable(
                name: "fault_catalog");

            migrationBuilder.DropTable(
                name: "task_versions");

            migrationBuilder.DropTable(
                name: "tasks");

            migrationBuilder.DropTable(
                name: "scenarios");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:Enum:attempt_status", "queued,provisioning,ready,active,completed,failed,expired,cancelled")
                .OldAnnotation("Npgsql:Enum:task_state", "draft,validating,trial,published,deprecated");
        }
    }
}
