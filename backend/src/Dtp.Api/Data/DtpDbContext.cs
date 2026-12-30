using Dtp.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Npgsql.NameTranslation;

namespace Dtp.Api.Data;

/// <summary>
/// 元数据库 DbContext（03）。枚举使用 PostgreSQL 原生类型，名字为 snake_case（03 §1）。
/// </summary>
public sealed class DtpDbContext(DbContextOptions<DtpDbContext> options) : DbContext(options)
{
    public static readonly NpgsqlSnakeCaseNameTranslator EnumNameTranslator = new();

    public DbSet<SchemaMeta> SchemaMeta => Set<SchemaMeta>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Scenario> Scenarios => Set<Scenario>();
    public DbSet<TrainingTask> Tasks => Set<TrainingTask>();
    public DbSet<TaskVersion> TaskVersions => Set<TaskVersion>();
    public DbSet<FaultCase> Cases => Set<FaultCase>();
    public DbSet<FaultCatalogEntry> FaultCatalog => Set<FaultCatalogEntry>();
    public DbSet<Attempt> Attempts => Set<Attempt>();
    public DbSet<AttemptJob> AttemptJobs => Set<AttemptJob>();
    public DbSet<AttemptEvent> AttemptEvents => Set<AttemptEvent>();
    public DbSet<AttemptContainer> AttemptContainers => Set<AttemptContainer>();
    public DbSet<CheckpointProgress> CheckpointProgress => Set<CheckpointProgress>();
    public DbSet<EvaluationRun> EvaluationRuns => Set<EvaluationRun>();
    public DbSet<AttemptTruth> AttemptTruth => Set<AttemptTruth>();
    public DbSet<HintUsage> HintUsages => Set<HintUsage>();
    public DbSet<ErModel> ErModels => Set<ErModel>();
    public DbSet<OperationAudit> OperationAudit => Set<OperationAudit>();
    public DbSet<PlatformEvent> PlatformEvents => Set<PlatformEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresEnum<TaskState>(name: "task_state", nameTranslator: EnumNameTranslator);
        modelBuilder.HasPostgresEnum<AttemptStatus>(name: "attempt_status", nameTranslator: EnumNameTranslator);
        modelBuilder.HasPostgresEnum<JobType>(name: "job_type", nameTranslator: EnumNameTranslator);
        modelBuilder.HasPostgresEnum<JobStatus>(name: "job_status", nameTranslator: EnumNameTranslator);
        modelBuilder.HasPostgresEnum<CheckStatus>(name: "check_status", nameTranslator: EnumNameTranslator);
        modelBuilder.HasPostgresEnum<EvalTrigger>(name: "eval_trigger", nameTranslator: EnumNameTranslator);
        modelBuilder.HasPostgresEnum<AuditSource>(name: "audit_source", nameTranslator: EnumNameTranslator);
        modelBuilder.HasPostgresEnum<ContainerRole>(name: "container_role", nameTranslator: EnumNameTranslator);

        modelBuilder.Entity<SchemaMeta>(e =>
        {
            e.ToTable("schema_meta");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasColumnName("key").HasMaxLength(64);
            e.Property(x => x.Value).HasColumnName("value").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });

        ConfigureUsers(modelBuilder);
        ConfigureScenarios(modelBuilder);
        ConfigureTasks(modelBuilder);
        ConfigureTaskVersions(modelBuilder);
        ConfigureFaultCatalog(modelBuilder);
        ConfigureCases(modelBuilder);
        ConfigureAttempts(modelBuilder);
        ConfigureAttemptJobs(modelBuilder);
        ConfigureAttemptEvents(modelBuilder);
        ConfigureAttemptContainers(modelBuilder);
        ConfigureCheckpointProgress(modelBuilder);
        ConfigureEvaluationRuns(modelBuilder);
        ConfigureAttemptTruth(modelBuilder);
        ConfigureHintUsages(modelBuilder);
        ConfigureErModels(modelBuilder);
        ConfigureOperationAudit(modelBuilder);
        ConfigurePlatformEvents(modelBuilder);
    }

    private static void ConfigureUsers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.Username).HasColumnName("username").IsRequired();
            e.Property(x => x.DisplayName).HasColumnName("display_name").IsRequired();
            e.Property(x => x.PasswordHash).HasColumnName("password_hash").IsRequired();
            e.Property(x => x.IsAdmin).HasColumnName("is_admin").HasDefaultValue(false);
            e.Property(x => x.Interests).HasColumnName("interests").HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
            e.Property(x => x.RefreshTokenHash).HasColumnName("refresh_token_hash");
            e.Property(x => x.DisabledAt).HasColumnName("disabled_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(x => x.Username).IsUnique().HasDatabaseName("ux_users_username");
        });
    }

    private static void ConfigureScenarios(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Scenario>(e =>
        {
            e.ToTable("scenarios");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.Slug).HasColumnName("slug").IsRequired();
            e.Property(x => x.Name).HasColumnName("name").IsRequired();
            e.Property(x => x.Description).HasColumnName("description").IsRequired();
            e.Property(x => x.Seq).HasColumnName("seq");
            e.Property(x => x.Icon).HasColumnName("icon").IsRequired();
            e.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("ux_scenarios_slug");
        });
    }

    private static void ConfigureTasks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TrainingTask>(e =>
        {
            e.ToTable("tasks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.Slug).HasColumnName("slug").IsRequired();
            e.Property(x => x.ScenarioId).HasColumnName("scenario_id");
            e.Property(x => x.AuthorUserId).HasColumnName("author_user_id");
            e.Property(x => x.Seq).HasColumnName("seq");
            e.Property(x => x.ActiveVersionId).HasColumnName("active_version_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("ux_tasks_slug");
            e.HasIndex(x => new { x.ScenarioId, x.Seq }).HasDatabaseName("ix_tasks_scenario_seq");
            e.HasOne(x => x.Scenario).WithMany().HasForeignKey(x => x.ScenarioId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
            // active_version_id 与 task_versions 存在循环引用，删除行为设为 NoAction；约束在数据库层保留
            e.HasOne(x => x.ActiveVersion).WithMany().HasForeignKey(x => x.ActiveVersionId).OnDelete(DeleteBehavior.NoAction);
        });
    }

    private static void ConfigureTaskVersions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TaskVersion>(e =>
        {
            e.ToTable("task_versions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.TaskId).HasColumnName("task_id");
            e.Property(x => x.Version).HasColumnName("version").IsRequired();
            e.Property(x => x.State).HasColumnName("state").HasColumnType("task_state");
            e.Property(x => x.SchemaVersion).HasColumnName("schema_version");
            e.Property(x => x.ContentHash).HasColumnName("content_hash").IsRequired();
            e.Property(x => x.PackageObjectKey).HasColumnName("package_object_key").IsRequired();
            e.Property(x => x.DraftObjectKey).HasColumnName("draft_object_key");
            e.Property(x => x.Title).HasColumnName("title").IsRequired();
            e.Property(x => x.Summary).HasColumnName("summary").IsRequired();
            e.Property(x => x.Difficulty).HasColumnName("difficulty");
            e.Property(x => x.EstimatedMinutes).HasColumnName("estimated_minutes");
            e.Property(x => x.DbEngine).HasColumnName("db_engine").IsRequired();
            e.Property(x => x.Topology).HasColumnName("topology").IsRequired();
            e.Property(x => x.Tags).HasColumnName("tags").HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
            e.Property(x => x.KnowledgePoints).HasColumnName("knowledge_points").HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
            e.Property(x => x.Manifest).HasColumnName("manifest").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.CheckpointCount).HasColumnName("checkpoint_count");
            e.Property(x => x.TrialSeed).HasColumnName("trial_seed");
            e.Property(x => x.TrialResult).HasColumnName("trial_result").HasColumnType("jsonb");
            e.Property(x => x.TrialPassedAt).HasColumnName("trial_passed_at");
            e.Property(x => x.ReviewedBy).HasColumnName("reviewed_by");
            e.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
            e.Property(x => x.PublishedBy).HasColumnName("published_by");
            e.Property(x => x.PublishedAt).HasColumnName("published_at");
            e.Property(x => x.ArchivedAt).HasColumnName("archived_at");
            e.HasIndex(x => new { x.TaskId, x.Version }).IsUnique().HasDatabaseName("ux_task_versions_task_version");
            e.HasIndex(x => x.ContentHash).IsUnique().HasDatabaseName("ux_task_versions_content_hash");
            e.HasOne(x => x.Task).WithMany(t => t.Versions).HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.PublishedBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedBy).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_task_versions_difficulty", "difficulty BETWEEN 1 AND 5");
                t.HasCheckConstraint("ck_task_versions_estimated_minutes", "estimated_minutes BETWEEN 1 AND 240");
                t.HasCheckConstraint("ck_task_versions_manifest_jsonb", "jsonb_typeof(manifest) = 'object'");
            });
        });
    }

    private static void ConfigureFaultCatalog(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FaultCatalogEntry>(e =>
        {
            e.ToTable("fault_catalog");
            e.HasKey(x => x.FaultId);
            e.Property(x => x.FaultId).HasColumnName("fault_id");
            e.Property(x => x.CatalogVersion).HasColumnName("catalog_version");
            e.Property(x => x.Name).HasColumnName("name").IsRequired();
            e.Property(x => x.Category).HasColumnName("category").IsRequired();
            e.Property(x => x.Executor).HasColumnName("executor").IsRequired();
            e.Property(x => x.RequiresFile).HasColumnName("requires_file");
            e.Property(x => x.AllowedTopologies).HasColumnName("allowed_topologies").HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
            e.Property(x => x.ParamsSchema).HasColumnName("params_schema").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.DefaultTimeoutSeconds).HasColumnName("default_timeout_seconds");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_fault_catalog_category", "category IN ('BIZ','OPS','MIG','REP')");
                t.HasCheckConstraint("ck_fault_catalog_executor", "executor IN ('sql','container','control','replication')");
                t.HasCheckConstraint("ck_fault_catalog_params_schema_jsonb", "jsonb_typeof(params_schema) = 'object'");
            });
        });
    }

    private static void ConfigureCases(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FaultCase>(e =>
        {
            e.ToTable("cases");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.Slug).HasColumnName("slug").IsRequired();
            e.Property(x => x.Title).HasColumnName("title").IsRequired();
            e.Property(x => x.Symptom).HasColumnName("symptom").IsRequired();
            e.Property(x => x.FaultId).HasColumnName("fault_id").IsRequired();
            e.Property(x => x.TaskId).HasColumnName("task_id");
            e.Property(x => x.Seq).HasColumnName("seq");
            e.Property(x => x.Published).HasColumnName("published");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("ux_cases_slug");
            e.HasIndex(x => x.Seq).HasFilter("published").HasDatabaseName("ix_cases_seq");
            e.HasOne(x => x.Fault).WithMany().HasForeignKey(x => x.FaultId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Task).WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.SetNull);
        });
    }

    private static void ConfigureAttempts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Attempt>(e =>
        {
            e.ToTable("attempts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.Property(x => x.TaskVersionId).HasColumnName("task_version_id");
            e.Property(x => x.Status).HasColumnName("status").HasColumnType("attempt_status");
            e.Property(x => x.Seed).HasColumnName("seed");
            e.Property(x => x.DerivedParams).HasColumnName("derived_params").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.IsTrialRun).HasColumnName("is_trial_run");
            // 03 §4.3 提到 attempts.evaluation_dirty（判定执行期间的新触发标记）；03 表未列出，本迁移补列并同步文档
            e.Property(x => x.EvaluationDirty).HasColumnName("evaluation_dirty").HasDefaultValue(false);
            e.Property(x => x.Completion).HasColumnName("completion").HasPrecision(5, 1);
            e.Property(x => x.CompletionUpdatedAt).HasColumnName("completion_updated_at");
            e.Property(x => x.DeadlineAt).HasColumnName("deadline_at");
            e.Property(x => x.GraceUntilAt).HasColumnName("grace_until_at");
            e.Property(x => x.HintPenalty).HasColumnName("hint_penalty").HasPrecision(3, 2);
            e.Property(x => x.QueuedAt).HasColumnName("queued_at");
            e.Property(x => x.ProvisionedAt).HasColumnName("provisioned_at");
            e.Property(x => x.StartedAt).HasColumnName("started_at");
            e.Property(x => x.CompletedAt).HasColumnName("completed_at");
            e.Property(x => x.FinishedAt).HasColumnName("finished_at");
            e.Property(x => x.EndReason).HasColumnName("end_reason");
            e.Property(x => x.LastActivityAt).HasColumnName("last_activity_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            // 03 §4.3：同一用户同时只有 1 个进行中的尝试
            e.HasIndex(x => x.UserId)
                .IsUnique()
                .HasFilter("status IN ('queued','provisioning','ready','active')")
                .HasDatabaseName("ux_attempts_one_active");
            e.HasIndex(x => new { x.UserId, x.CreatedAt }).HasDatabaseName("ix_attempts_user_created");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.TaskVersion).WithMany().HasForeignKey(x => x.TaskVersionId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_attempts_completion", "completion BETWEEN 0 AND 100");
                t.HasCheckConstraint("ck_attempts_hint_penalty", "hint_penalty BETWEEN 0 AND 1");
                t.HasCheckConstraint("ck_attempts_derived_params_jsonb", "jsonb_typeof(derived_params) = 'object'");
            });
        });
    }

    private static void ConfigureAttemptJobs(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AttemptJob>(e =>
        {
            e.ToTable("attempt_jobs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.JobType).HasColumnName("job_type").HasColumnType("job_type");
            e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.Status).HasColumnName("status").HasColumnType("job_status");
            e.Property(x => x.Priority).HasColumnName("priority");
            e.Property(x => x.AttemptCount).HasColumnName("attempt_count");
            e.Property(x => x.MaxAttempts).HasColumnName("max_attempts").HasDefaultValue(3);
            e.Property(x => x.LeasedBy).HasColumnName("leased_by");
            e.Property(x => x.LeaseExpiresAt).HasColumnName("lease_expires_at");
            e.Property(x => x.AvailableAt).HasColumnName("available_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.FinishedAt).HasColumnName("finished_at");
            e.Property(x => x.LastError).HasColumnName("last_error");
            // 03 §4.3：同一尝试同一类型同时最多一个未完成作业（evaluate 合并的基础）
            e.HasIndex(x => new { x.AttemptId, x.JobType })
                .IsUnique()
                .HasFilter("status IN ('pending','leased')")
                .HasDatabaseName("ux_jobs_one_active");
            e.HasIndex(x => new { x.Priority, x.Id })
                .HasFilter("status = 'pending'")
                .HasDatabaseName("ix_jobs_pending");
            e.HasIndex(x => x.LeaseExpiresAt)
                .HasFilter("status = 'leased'")
                .HasDatabaseName("ix_jobs_leased");
            e.HasOne(x => x.Attempt).WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_attempt_jobs_payload_jsonb", "jsonb_typeof(payload) = 'object'");
                t.HasCheckConstraint("ck_attempt_jobs_attempt_count", "attempt_count >= 0 AND attempt_count <= max_attempts");
            });
        });
    }

    private static void ConfigureAttemptEvents(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AttemptEvent>(e =>
        {
            e.ToTable("attempt_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.OccurredAt).HasColumnName("occurred_at");
            e.Property(x => x.FromStatus).HasColumnName("from_status").HasColumnType("attempt_status");
            e.Property(x => x.ToStatus).HasColumnName("to_status").HasColumnType("attempt_status");
            e.Property(x => x.Actor).HasColumnName("actor").IsRequired();
            e.Property(x => x.ActorUserId).HasColumnName("actor_user_id");
            e.Property(x => x.Reason).HasColumnName("reason").IsRequired();
            e.Property(x => x.Detail).HasColumnName("detail").HasColumnType("jsonb");
            e.HasIndex(x => new { x.AttemptId, x.OccurredAt }).HasDatabaseName("ix_attempt_events_attempt");
            e.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureAttemptContainers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AttemptContainer>(e =>
        {
            e.ToTable("attempt_containers");
            e.HasKey(x => new { x.AttemptId, x.Role });
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.Role).HasColumnName("role").HasColumnType("container_role");
            e.Property(x => x.ContainerName).HasColumnName("container_name").IsRequired();
            e.Property(x => x.ContainerId).HasColumnName("container_id").IsRequired();
            e.Property(x => x.NetworkName).HasColumnName("network_name").IsRequired();
            e.Property(x => x.PublishedPort).HasColumnName("published_port");
            e.Property(x => x.State).HasColumnName("state").IsRequired();
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.RemovedAt).HasColumnName("removed_at");
            e.Property(x => x.Engine).HasColumnName("engine");
            e.Property(x => x.Port).HasColumnName("port");
            e.Property(x => x.PasswordCipher).HasColumnName("password_cipher");
            e.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureCheckpointProgress(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CheckpointProgress>(e =>
        {
            e.ToTable("checkpoint_progress");
            e.HasKey(x => new { x.AttemptId, x.CheckpointId });
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.CheckpointId).HasColumnName("checkpoint_id");
            e.Property(x => x.Seq).HasColumnName("seq");
            e.Property(x => x.Status).HasColumnName("status").HasColumnType("check_status");
            e.Property(x => x.Weight).HasColumnName("weight");
            e.Property(x => x.HintUsed).HasColumnName("hint_used");
            e.Property(x => x.Contribution).HasColumnName("contribution").HasPrecision(5, 1);
            e.Property(x => x.Actual).HasColumnName("actual").HasColumnType("jsonb");
            e.Property(x => x.Detail).HasColumnName("detail");
            e.Property(x => x.DurationMs).HasColumnName("duration_ms");
            e.Property(x => x.Truncated).HasColumnName("truncated");
            e.Property(x => x.EvalSeq).HasColumnName("eval_seq");
            e.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
            e.HasIndex(x => new { x.AttemptId, x.Seq }).HasDatabaseName("ix_checkpoint_progress_attempt_seq");
            e.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureEvaluationRuns(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EvaluationRun>(e =>
        {
            e.ToTable("evaluation_runs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.Seq).HasColumnName("seq");
            e.Property(x => x.Trigger).HasColumnName("trigger").HasColumnType("eval_trigger");
            e.Property(x => x.StartedAt).HasColumnName("started_at");
            e.Property(x => x.FinishedAt).HasColumnName("finished_at");
            e.Property(x => x.DurationMs).HasColumnName("duration_ms");
            e.Property(x => x.CompletionAfter).HasColumnName("completion_after").HasPrecision(5, 1);
            e.Property(x => x.ChangedCount).HasColumnName("changed_count");
            e.Property(x => x.Partial).HasColumnName("partial");
            e.Property(x => x.Error).HasColumnName("error");
            e.HasIndex(x => new { x.AttemptId, x.Seq }).IsUnique().HasDatabaseName("ux_evaluation_runs_attempt_seq");
            e.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureAttemptTruth(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AttemptTruth>(e =>
        {
            e.ToTable("attempt_truth");
            e.HasKey(x => x.AttemptId);
            e.Property(x => x.AttemptId).HasColumnName("attempt_id").ValueGeneratedNever();
            e.Property(x => x.Values).HasColumnName("values").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.HasOne<Attempt>().WithOne().HasForeignKey<AttemptTruth>(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_attempt_truth_values_jsonb", "jsonb_typeof(values) = 'object'"));
        });
    }

    private static void ConfigureHintUsages(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HintUsage>(e =>
        {
            e.ToTable("hint_usages");
            e.HasKey(x => new { x.AttemptId, x.CheckpointId });
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.CheckpointId).HasColumnName("checkpoint_id");
            e.Property(x => x.UsedAt).HasColumnName("used_at");
            e.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureErModels(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ErModel>(e =>
        {
            e.ToTable("er_models");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.Model).HasColumnName("model").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.IsFrozen).HasColumnName("is_frozen").HasDefaultValue(false);
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.HasIndex(x => new { x.AttemptId, x.Version }).IsUnique().HasDatabaseName("ux_er_models_attempt_version");
            e.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_er_models_model_jsonb", "jsonb_typeof(model) = 'object'"));
        });
    }

    private static void ConfigureOperationAudit(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OperationAudit>(e =>
        {
            e.ToTable("operation_audit");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.AttemptId).HasColumnName("attempt_id");
            e.Property(x => x.SessionId).HasColumnName("session_id");
            e.Property(x => x.Seq).HasColumnName("seq");
            e.Property(x => x.OccurredAt).HasColumnName("occurred_at");
            e.Property(x => x.Source).HasColumnName("source").HasColumnType("audit_source");
            e.Property(x => x.Role).HasColumnName("role").HasColumnType("container_role");
            e.Property(x => x.Text).HasColumnName("text").IsRequired();
            e.Property(x => x.ExitCode).HasColumnName("exit_code");
            e.Property(x => x.DurationMs).HasColumnName("duration_ms");
            e.Property(x => x.RowsAffected).HasColumnName("rows_affected");
            e.Property(x => x.Truncated).HasColumnName("truncated");
            e.Property(x => x.Error).HasColumnName("error");
            e.HasIndex(x => new { x.AttemptId, x.Seq }).HasDatabaseName("ix_operation_audit_attempt_seq");
            e.HasOne<Attempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigurePlatformEvents(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlatformEvent>(e =>
        {
            e.ToTable("platform_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            e.Property(x => x.OccurredAt).HasColumnName("occurred_at");
            e.Property(x => x.ActorUserId).HasColumnName("actor_user_id");
            e.Property(x => x.Action).HasColumnName("action").IsRequired();
            e.Property(x => x.TargetType).HasColumnName("target_type");
            e.Property(x => x.TargetId).HasColumnName("target_id");
            e.Property(x => x.Detail).HasColumnName("detail").HasColumnType("jsonb");
            e.HasIndex(x => new { x.TargetType, x.TargetId }).HasDatabaseName("ix_platform_events_target");
        });
    }
}

public static class DtpNpgsqlExtensions
{
    /// <summary>统一 Npgsql 选项：命令超时与原生枚举映射（读取与写入都依赖 MapEnum）。</summary>
    public static DbContextOptionsBuilder<T> UseDtpMetadataDatabase<T>(this DbContextOptionsBuilder<T> builder, string connectionString)
        where T : DbContext
    {
        builder.UseNpgsql(connectionString, npg => npg
            .CommandTimeout(2)
            .MapEnum<TaskState>("task_state", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<AttemptStatus>("attempt_status", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<JobType>("job_type", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<JobStatus>("job_status", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<CheckStatus>("check_status", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<EvalTrigger>("eval_trigger", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<AuditSource>("audit_source", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<ContainerRole>("container_role", nameTranslator: DtpDbContext.EnumNameTranslator));
        return builder;
    }

    public static DbContextOptionsBuilder UseDtpMetadataDatabase(this DbContextOptionsBuilder builder, string connectionString)
    {
        builder.UseNpgsql(connectionString, npg => npg
            .CommandTimeout(2)
            .MapEnum<TaskState>("task_state", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<AttemptStatus>("attempt_status", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<JobType>("job_type", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<JobStatus>("job_status", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<CheckStatus>("check_status", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<EvalTrigger>("eval_trigger", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<AuditSource>("audit_source", nameTranslator: DtpDbContext.EnumNameTranslator)
            .MapEnum<ContainerRole>("container_role", nameTranslator: DtpDbContext.EnumNameTranslator));
        return builder;
    }
}
