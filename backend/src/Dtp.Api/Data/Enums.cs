namespace Dtp.Api.Data;

// 03 §3 枚举类型（M1 先建立账号/目录/attempt 骨架所需的三个；其余随 M2–M6 加入）
public enum TaskState
{
    Draft,
    Validating,
    Trial,
    Published,
    Deprecated,
}

public enum AttemptStatus
{
    Queued,
    Provisioning,
    Ready,
    Active,
    Completed,
    Failed,
    Expired,
    Cancelled,
}

public enum JobType
{
    Provision,
    Evaluate,
    Destroy,
    RebuildReplica,
}

public enum JobStatus
{
    Pending,
    Leased,
    Done,
    Failed,
    Cancelled,
}

public enum CheckStatus
{
    Met,
    Unmet,
    Error,
}

public enum EvalTrigger
{
    Initial,
    Operation,
    Periodic,
    Manual,
}

public enum AuditSource
{
    SqlWorkbench,
    Terminal,
    Generator,
    Evaluator,
    Platform,
}

public enum ContainerRole
{
    Primary,
    Master,
    Replica,
    Source,
    Target,
    Standby,
}
