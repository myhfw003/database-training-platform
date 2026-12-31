namespace Dtp.Api.Data;

/// <summary>
/// M1 内置种子数据（03 §4.2）：七个场景、故障目录最小集、22 个实验占位、6 个故障案例入口。
/// 实验包清单与检查点在 M3 由 tasks/ 下的真实任务包导入替换，这里是列表/详情接口可用的占位版本。
/// </summary>
public static class SeedData
{
    public sealed record ScenarioSeed(string Slug, string Name, string Description, int Seq, string Icon);

    public sealed record FaultSeed(
        string FaultId, string Name, string Category, string Executor, bool RequiresFile,
        string[] AllowedTopologies, string ParamsSchemaJson, int DefaultTimeoutSeconds);

    public sealed record TaskSeed(
        string Slug, string Title, string Summary, string ScenarioSlug, short Difficulty, int EstimatedMinutes,
        string DbEngine, string Topology, string[] Tags);

    public sealed record CaseSeed(string Slug, string Title, string Symptom, string FaultId, string TaskSlug, int Seq);

    public static readonly ScenarioSeed[] Scenarios =
    [
        new("design", "数据库设计", "ER 建模、主外键、规范化与索引设计", 1, "design"),
        new("seed", "模拟数据", "批量造数、规则分布与写入性能", 2, "seed"),
        new("backup", "备份还原", "逻辑/物理备份、时间点恢复与故障处理", 3, "backup"),
        new("migrate", "数据迁移", "同构与异构迁移、类型映射与时区字符集", 4, "migrate"),
        new("perf", "性能优化", "慢查询、执行计划、索引与锁等待", 5, "perf"),
        new("security", "权限安全", "用户与角色、最小权限、审计", 6, "security"),
        new("replication", "主从复制", "一主一从、延迟排查与从库重建", 7, "replication"),
    ];

    // 05 故障注入目录全量种子（41 个类型）；fault_catalog 按 faultId 幂等写入，已发布编号不复用、不改语义。
    public static readonly FaultSeed[] Faults =
    [
        new("BIZ-DELETE-NO-WHERE", "无 WHERE 条件的 DELETE", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-UPDATE-NO-WHERE", "无 WHERE 条件的 UPDATE", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-DELETE-WRONG-CONDITION", "条件写错的 DELETE", "BIZ", "sql", true, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"miscondition":{"type":"string"}}}""", 30),
        new("BIZ-DROP-TABLE", "误删表", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-TRUNCATE-TABLE", "误清空表", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-DROP-COLUMN", "误删列", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-ALTER-TYPE-NARROW", "字段类型改窄", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-DROP-INDEX", "误删索引", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-DROP-FK-OR-CHECK", "误删约束", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("BIZ-INSERT-DUPLICATE", "重复插入", "BIZ", "sql", true, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"rows":{"type":"integer","minimum":1,"maximum":10000,"default":100}}}""", 30),
        new("BIZ-IMPLICIT-COMMIT-MID-TX", "事务中途被隐式提交", "BIZ", "sql", true, ["single"],
            """{}""", 30),
        new("OPS-DISK-FULL", "磁盘写满", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"fillPercent":{"type":"integer","minimum":1,"maximum":100,"default":95}}}""", 60),
        new("OPS-DATA-DIR-CORRUPT", "数据文件损坏", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"file":{"type":"string","enum":["ibdata1","pg_control","redo"]}},"required":["file"]}""", 60),
        new("OPS-SERVICE-STOPPED", "数据库服务被停止", "OPS", "control", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"signal":{"type":"string","enum":["TERM","KILL"],"default":"TERM"}}}""", 30),
        new("OPS-LOCK-CONTENTION", "锁阻塞", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"holdSeconds":{"type":"integer","minimum":1,"maximum":600,"default":30}}}""", 30),
        new("OPS-DEADLOCK", "死锁", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"repeatSeconds":{"type":"integer","minimum":1,"maximum":600,"default":30}}}""", 30),
        new("OPS-CONNECTION-EXHAUSTED", "连接数耗尽", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"connections":{"type":"integer","minimum":10,"maximum":1000,"default":10},"holdSeconds":{"type":"integer","minimum":1,"maximum":600,"default":60}}}""", 30),
        new("OPS-SLOW-QUERY", "慢查询", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"holdSeconds":{"type":"integer","minimum":1,"maximum":600,"default":60}}}""", 30),
        new("OPS-BACKUP-FILE-TRUNCATED", "备份文件被截断", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"targetPath":{"type":"string"},"keepPercent":{"type":"integer","minimum":1,"maximum":99,"default":50}},"required":["targetPath"]}""", 30),
        new("OPS-BINLOG-DISABLED", "binlog/WAL 被关闭", "OPS", "container", false, ["single"],
            """{}""", 60),
        new("OPS-CONFIG-OVERRIDE", "配置被错误覆盖", "OPS", "container", false, ["single"],
            """{"type":"object","additionalProperties":false,"properties":{"configFile":{"type":"string","enum":["my.cnf","postgresql.conf"]},"setting":{"type":"string"},"value":{"type":"string"}},"required":["configFile","setting","value"]}""", 60),
        new("MIG-CHARSET-MISMATCH", "字符集不匹配", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"charset":{"type":"string","default":"latin1"}}}""", 30),
        new("MIG-PK-CONFLICT", "主键冲突", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"table":{"type":"string"},"rows":{"type":"integer","minimum":1,"maximum":10000,"default":10}},"required":["table"]}""", 30),
        new("MIG-FK-ORDER-DROP", "外键顺序错误", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"tables":{"type":"array","items":{"type":"string"}}},"required":["tables"]}""", 30),
        new("MIG-TYPE-INCOMPATIBLE", "目标列类型不兼容", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"column":{"type":"string"},"toType":{"type":"string"}},"required":["column","toType"]}""", 30),
        new("MIG-DATETIME-TIMEZONE-SHIFT", "时间时区偏移", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"table":{"type":"string"},"column":{"type":"string"}},"required":["table","column"]}""", 30),
        new("MIG-BIGINT-AUTOINCREMENT-OVERFLOW", "自增值溢出", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"table":{"type":"string"}},"required":["table"]}""", 30),
        new("MIG-NULL-TO-NOT-NULL", "NULL 迁入 NOT NULL 列", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"table":{"type":"string"},"column":{"type":"string"}},"required":["table","column"]}""", 30),
        new("MIG-TRIGGER-SIDE-EFFECT", "触发器副作用", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"trigger":{"type":"string"}},"required":["trigger"]}""", 30),
        new("MIG-ROWS-SILENTLY-DROPPED", "导入静默丢行", "MIG", "container", false, ["migration", "single"],
            """{"type":"object","additionalProperties":false,"properties":{"role":{"type":"string","default":"target"},"table":{"type":"string"},"rows":{"type":"integer","minimum":1,"maximum":100000,"default":10}},"required":["table"]}""", 30),
        new("REP-SQL-THREAD-STOPPED", "复制 SQL 线程停止", "REP", "replication", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"engine":{"type":"string","enum":["mysql","pg"]}}}""", 30),
        new("REP-IO-THREAD-STOPPED", "复制 IO 线程停止", "REP", "replication", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"engine":{"type":"string","enum":["mysql","pg"]}}}""", 30),
        new("REP-LAG-INDUCED", "复制延迟注入", "REP", "container", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"lagSeconds":{"type":"integer","minimum":1,"maximum":3600,"default":30}}}""", 30),
        new("REP-BINLOG-EXPIRED", "binlog/WAL 已过期", "REP", "container", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"purgeCount":{"type":"integer","minimum":1,"maximum":100,"default":1}}}""", 30),
        new("REP-SKIPPED-TRANSACTION", "跳过事务", "REP", "replication", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"count":{"type":"integer","minimum":1,"maximum":100,"default":1}}}""", 30),
        new("REP-REPLICA-READONLY-OFF", "从库只读关闭", "REP", "container", false, ["mysql-replication", "pg-replication"],
            """{}""", 30),
        new("REP-DIVERGED-DATA", "从库数据分叉", "REP", "container", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"table":{"type":"string"},"rows":{"type":"integer","minimum":1,"maximum":10000,"default":5}},"required":["table"]}""", 30),
        new("REP-SERVER-ID-DUPLICATE", "server_id 重复", "REP", "container", false, ["mysql-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"id":{"type":"integer"}}}""", 60),
        new("REP-SOURCE-HOST-CHANGED", "复制源地址错误", "REP", "container", false, ["mysql-replication", "pg-replication"],
            """{}""", 60),
        new("REP-MASTER-CRASH", "主库宕机", "REP", "control", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"signal":{"type":"string","enum":["KILL","STOP"],"default":"KILL"}}}""", 30),
        new("REP-REPLICA-CRASH", "从库宕机", "REP", "control", false, ["mysql-replication", "pg-replication"],
            """{"type":"object","additionalProperties":false,"properties":{"signal":{"type":"string","enum":["KILL","STOP"],"default":"KILL"}}}""", 30),
    ];

    public static readonly TaskSeed[] Tasks =
    [
        new("er-order-design", "订单系统的 ER 模型设计", "为订单业务绘制 ER 模型并用 DDL 落地：实体、主外键、约束与索引。", "design", 2, 30, "both", "single", ["ER设计", "DDL"]),
        new("er-normalize-3nf", "把冗余表规范化到第三范式", "从一张宽表出发消除传递依赖与冗余，并验证规范化后的结构。", "design", 3, 40, "both", "single", ["范式", "ER设计"]),
        new("seed-bulk-insert", "百万行订单数据批量造数", "用批量 INSERT 或存储过程在限定时间内造出符合分布要求的订单数据。", "seed", 2, 30, "mysql", "single", ["批量造数", "写入性能"]),
        new("backup-delete-no-where", "误执行无 WHERE 的 DELETE 后恢复", "整表被清空，用逻辑备份配合 binlog 把数据恢复到一致性时点。", "backup", 2, 30, "mysql", "single", ["备份还原", "binlog"]),
        new("backup-drop-table", "误删表后的恢复", "表被 DROP，从备份恢复表结构与数据并补齐后续变更。", "backup", 2, 25, "mysql", "single", ["备份还原", "结构恢复"]),
        new("backup-wrong-condition", "条件写错的 DELETE 局部恢复", "只删错了一部分行，按条件精确恢复被删数据。", "backup", 3, 35, "mysql", "single", ["备份还原", "精确恢复"]),
        new("backup-update-no-where", "无 WHERE 的 UPDATE 全表改错", "所有行被改成同一个值，借助备份与 binlog 找回原值。", "backup", 2, 30, "mysql", "single", ["备份还原", "binlog"]),
        new("perf-slow-query", "慢查询定位与优化", "从慢日志找到慢查询，用 EXPLAIN 分析访问路径并优化到阈值内。", "perf", 3, 30, "mysql", "single", ["慢查询", "执行计划"]),
        new("perf-index-choice", "索引选择与最左前缀", "为多条件查询设计合适的联合索引并验证执行计划。", "perf", 3, 30, "mysql", "single", ["索引", "执行计划"]),
        new("ops-service-stopped", "数据库服务被停掉", "实例停止后排查日志与配置，恢复服务。", "perf", 2, 20, "mysql", "single", ["故障排查", "运维"]),
        new("ops-connection-exhausted", "连接数被占满", "定位占用连接的会话并恢复可用连接。", "perf", 3, 30, "mysql", "single", ["连接管理", "运维"]),
        new("ops-disk-full", "数据盘写满", "定位占满磁盘的文件，清理并恢复写入。", "perf", 3, 30, "mysql", "single", ["磁盘", "运维"]),
        new("sec-least-privilege", "最小权限账号与授权", "创建只读/读写账号并按最小权限原则授予表级与列级权限。", "security", 2, 25, "mysql", "single", ["权限", "授权"]),
        new("mig-charset", "迁移后的字符集乱码", "MySQL 迁到 PostgreSQL 后中文乱码，定位编码问题并正确迁移。", "migrate", 3, 40, "both", "migration", ["字符集", "异构迁移"]),
        new("mig-pk-conflict", "迁移时主键冲突", "目标库已有数据，处理主键冲突完成幂等迁移。", "migrate", 3, 35, "both", "migration", ["主键冲突", "幂等"]),
        new("mig-drop-rows", "导入静默丢行", "目标行数比源端少，找出丢行原因并修复。", "migrate", 3, 30, "both", "migration", ["行数校验", "迁移"]),
        new("mig-timezone", "迁移后时间整体偏移", "时区语义不一致导致时间偏移，修正类型与时区设置。", "migrate", 3, 30, "both", "migration", ["时区", "迁移"]),
        new("rep-sql-thread-stopped", "复制 SQL 线程停止", "从库复制中断，排查错误并恢复复制。", "replication", 3, 35, "mysql", "mysql-replication", ["复制", "故障排查"]),
        new("rep-lag", "从库延迟越来越大", "定位复制延迟来源并让从库追平主库。", "replication", 3, 30, "mysql", "mysql-replication", ["复制延迟", "主从"]),
        new("rep-skipped-tx", "误跳过一个事务", "复制跳过事务导致数据不一致，修复主从差异。", "replication", 4, 40, "mysql", "mysql-replication", ["复制", "数据一致性"]),
        new("rep-diverged-data", "从库被误写导致数据分叉", "从库出现主库没有的数据，比对并重建一致从库。", "replication", 4, 40, "mysql", "mysql-replication", ["数据比对", "主从"]),
        new("rep-master-crash", "主库宕机与切换演练", "主库异常宕机后完成切换并校验数据完整性。", "replication", 4, 35, "mysql", "mysql-replication", ["主从切换", "故障演练"]),
        // ---- PostgreSQL 版（主推；与 MySQL 版并存） ----
        new("pg-backup-delete-no-where", "误执行无 WHERE 的 DELETE 后恢复", "orders 表被一条没有 WHERE 的 DELETE 清空，请利用故障前备份把数据恢复到故障前状态。（故障前逻辑备份在 /workspace/backup/database.sql）", "backup", 2, 30, "postgresql", "single", ["PostgreSQL"]),
        new("pg-backup-drop-table", "误删表后的恢复", "orders 表被 DROP，请从备份恢复表结构与全部数据。（故障前逻辑备份在 /workspace/backup/database.sql）", "backup", 2, 25, "postgresql", "single", ["PostgreSQL"]),
        new("pg-backup-update-no-where", "无 WHERE 的 UPDATE 全表改错", "一条没有条件的 UPDATE 把所有订单状态都改成了 cancelled，请从备份找回原状态值。（故障前逻辑备份在 /workspace/backup/database.sql）", "backup", 2, 30, "postgresql", "single", ["PostgreSQL"]),
        new("pg-backup-wrong-condition", "条件写错的 DELETE 局部恢复", "本意只删 pending 订单，实际把 paid 订单也删了，请从备份恢复已支付订单。（故障前逻辑备份在 /workspace/backup/database.sql）", "backup", 3, 35, "postgresql", "single", ["PostgreSQL"]),
        new("pg-er-normalize-3nf", "把冗余表规范化到第三范式", "orders_wide 同时存放了客户与商品信息，请拆分为满足 3NF 的表并迁移数据，保持数量与金额一致。", "design", 3, 40, "postgresql", "single", ["PostgreSQL", "范式", "ER设计"]),
        new("pg-er-order-design", "订单系统的 ER 模型设计", "为订单业务绘制 ER 模型并用 DDL 落地：客户、订单、订单明细三张表，主外键与约束齐全。", "design", 2, 30, "postgresql", "single", ["PostgreSQL", "ER设计", "DDL"]),
        new("pg-ops-connection-exhausted", "连接数被占满", "数据库连接被大量耗时会话占满，定位占用连接的会话并恢复可用连接。", "perf", 3, 30, "postgresql", "single", ["PostgreSQL"]),
        new("pg-ops-disk-full", "数据盘写满", "数据盘被写满导致无法写入，定位占满磁盘的文件、清理并恢复写入。", "perf", 3, 30, "postgresql", "single", ["PostgreSQL"]),
        new("pg-ops-service-stopped", "数据库服务被停掉", "数据库服务进程被停止，需要在拓扑视图重新启动并确认数据完好。", "perf", 2, 20, "postgresql", "single", ["PostgreSQL"]),
        new("pg-perf-index-choice", "索引选择与最左前缀", "查询按 status 过滤并按 created_at 排序，请设计联合索引让过滤与排序都能命中索引。", "perf", 3, 30, "postgresql", "single", ["PostgreSQL", "索引", "执行计划"]),
        new("pg-perf-slow-query", "慢查询定位与优化", "orders 表上有大量数据且存在后台慢查询。请为高频查询条件补充合适索引，消除全表扫描。", "perf", 3, 30, "postgresql", "single", ["PostgreSQL", "慢查询", "执行计划"]),
        new("pg-rep-diverged-data", "从库被误写导致数据分叉", "从库数据被人为删除了一部分，与主库不一致。请比对并恢复一致（可重建从库）。", "replication", 4, 40, "postgresql", "pg-replication", ["PostgreSQL", "复制", "主从"]),
        new("pg-rep-lag", "从库延迟越来越大", "从库复制延迟明显高于阈值。请定位延迟来源并让从库追平主库。", "replication", 3, 30, "postgresql", "pg-replication", ["PostgreSQL", "复制", "主从"]),
        new("pg-rep-master-crash", "主库宕机与恢复演练", "主库容器异常退出，业务不可写。请恢复主库服务并确认复制恢复正常。", "replication", 4, 35, "postgresql", "pg-replication", ["PostgreSQL", "复制", "主从"]),
        new("pg-rep-sql-thread-stopped", "复制 SQL 线程停止", "主从复制中断，从库不再应用主库变更。请在从库上排查并恢复 SQL 线程。", "replication", 3, 35, "postgresql", "pg-replication", ["PostgreSQL", "复制", "主从"]),
        new("pg-sec-least-privilege", "最小权限账号与授权", "为应用创建只读账号 app_ro：只能查询 orders 表，不能修改或删除，也不能访问 secrets 表。", "security", 2, 25, "postgresql", "single", ["PostgreSQL", "权限", "授权"]),
        new("pg-seed-bulk-insert", "千行订单数据批量造数", "在 orders 表中插入至少 1000 行订单数据，状态至少覆盖 3 种且金额为正数，建议使用批量 INSERT 或存储过程。", "seed", 2, 30, "postgresql", "single", ["PostgreSQL", "批量造数", "写入性能"]),
    ];

    public static readonly CaseSeed[] Cases =
    [
        new("table-wiped", "整表被清空了", "一条没有 WHERE 的 DELETE 删掉了全部数据，怎么恢复？", "BIZ-DELETE-NO-WHERE", "backup-delete-no-where", 1),
        new("no-where-update", "全表被改成错的值", "UPDATE 忘了写条件，所有订单状态都变成同一个值。", "BIZ-UPDATE-NO-WHERE", "backup-update-no-where", 2),
        new("charset-garbled", "迁移后中文变成乱码", "MySQL 迁到 PostgreSQL，文本列读出来是问号和乱码。", "MIG-CHARSET-MISMATCH", "mig-charset", 3),
        new("pk-conflict", "迁移报主键冲突", "目标库已有数据，导入时 Duplicate entry 主键冲突。", "MIG-PK-CONFLICT", "mig-pk-conflict", 4),
        new("replication-lag", "从库数据越来越旧", "主库查得到的数据，从库过了很久才出现。", "REP-LAG-INDUCED", "rep-lag", 5),
        new("disk-full", "磁盘写满了", "写入全部失败：No space left on device，实例还能救吗？", "OPS-DISK-FULL", "ops-disk-full", 6),
    ];
}
