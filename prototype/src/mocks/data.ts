export type ModuleKind =
  | 'design'
  | 'seed'
  | 'backup'
  | 'migrate'
  | 'perf'
  | 'security'
  | 'replication';

export const MODULES: Record<ModuleKind, { label: string; color: string; desc: string }> = {
  design: { label: '数据库设计', color: '#a78bfa', desc: 'ER 建模、主外键、规范化与索引设计' },
  seed: { label: '模拟数据', color: '#22d3ee', desc: '批量造数、规则分布与写入性能' },
  backup: { label: '备份还原', color: '#4c8dff', desc: '逻辑/物理备份、时间点恢复与故障处理' },
  migrate: { label: '数据迁移', color: '#fbbf24', desc: '同构与异构迁移、类型映射与时区字符集' },
  perf: { label: '性能优化', color: '#2dd4bf', desc: '慢查询、执行计划、索引与锁等待' },
  security: { label: '权限安全', color: '#fb7185', desc: '用户与角色、最小权限、审计' },
  replication: { label: '主从复制', color: '#38bdf8', desc: '一主一从、延迟排查与从库重建' },
};

export const SCENARIO_ORDER: ModuleKind[] = [
  'design',
  'seed',
  'backup',
  'migrate',
  'perf',
  'security',
  'replication',
];

export interface Lab {
  id: string;
  title: string;
  scenario: ModuleKind;
  difficulty: number;
  minutes: number;
  db: string;
  summary: string;
  env: string;
  knowledgePoints: string[];
  myCompletion: number; // 0 = 未开始
}

export const DEMO_LAB_ID = 'backup-delete-no-where';

export const labs: Lab[] = [
  {
    id: 'er-order-design',
    title: '订单库设计与建表',
    scenario: 'design',
    difficulty: 2,
    minutes: 30,
    db: 'MySQL 8.4',
    summary: '为客户、订单、订单明细三张表完成 ER 设计，生成 MySQL 建表语句并在沙箱中创建。',
    env: 'MySQL 8.4 · 单节点',
    knowledgePoints: ['ER 建模', '主外键', '规范化'],
    myCompletion: 100,
  },
  {
    id: 'er-normalize-3nf',
    title: '库表规范化与索引设计',
    scenario: 'design',
    difficulty: 3,
    minutes: 40,
    db: 'PostgreSQL',
    summary: '给定一张未规范化的宽表，拆分为符合 3NF 的表结构，并为高频查询设计索引。',
    env: 'PostgreSQL · 单节点',
    knowledgePoints: ['3NF', '函数依赖', '索引选择'],
    myCompletion: 0,
  },
  {
    id: 'seed-bulk-insert',
    title: '百万行模拟数据写入',
    scenario: 'seed',
    difficulty: 3,
    minutes: 35,
    db: 'MySQL 8.4',
    summary: '向 orders 表写入 100 万行测试数据，考察批量语句、事务与写入耗时。',
    env: 'MySQL 8.4 · 单节点',
    knowledgePoints: ['批量 INSERT', '事务提交', '写入性能'],
    myCompletion: 0,
  },
  {
    id: 'backup-delete-no-where',
    title: '误删订单后的恢复',
    scenario: 'backup',
    difficulty: 2,
    minutes: 45,
    db: 'MySQL 8.4',
    summary:
      '${invoices} 表被误执行了无 WHERE 条件的 DELETE，请先用逻辑备份保存当前状态，再从备份中恢复数据并保持索引完整。',
    env: 'MySQL 8.4 · 单节点 · 工作目录 /workspace',
    knowledgePoints: ['mysqldump', '备份还原', '索引恢复'],
    myCompletion: 0,
  },
  {
    id: 'backup-binlog-ptr',
    title: '时间点恢复：binlog 回放',
    scenario: 'backup',
    difficulty: 4,
    minutes: 50,
    db: 'MySQL 8.4',
    summary: 'order_items 表在 10:15 被误改，要求恢复到 10:14:59 的一致性状态。',
    env: 'MySQL 8.4 · 单节点（binlog 开启）',
    knowledgePoints: ['binlog', '时间点恢复', 'mysqlbinlog'],
    myCompletion: 0,
  },
  {
    id: 'backup-drop-table',
    title: '误删表之后',
    scenario: 'backup',
    difficulty: 2,
    minutes: 35,
    db: 'PostgreSQL',
    summary: 'invoices 表被 DROP TABLE 删除，请从备份中只恢复这一张表并保持外键关系。',
    env: 'PostgreSQL · 单节点',
    knowledgePoints: ['pg_dump', '单表恢复', '外键'],
    myCompletion: 100,
  },
  {
    id: 'backup-no-where-update',
    title: '全表被改错值后的恢复',
    scenario: 'backup',
    difficulty: 3,
    minutes: 40,
    db: 'MySQL 8.4',
    summary: '一条没有 WHERE 的 UPDATE 把所有订单状态改成同一个值，要求恢复误改前的数据。',
    env: 'MySQL 8.4 · 单节点',
    knowledgePoints: ['UPDATE 危害', '审计日志', '恢复策略'],
    myCompletion: 0,
  },
  {
    id: 'mig-charset',
    title: 'MySQL 到 PostgreSQL：字符集乱码',
    scenario: 'migrate',
    difficulty: 4,
    minutes: 50,
    db: 'MySQL + PostgreSQL',
    summary: '把 app 库迁移到 PostgreSQL 目标库，识别并修复字符集不兼容导致的乱码。',
    env: 'MySQL 8.4 + PostgreSQL · 迁移拓扑',
    knowledgePoints: ['字符集', '排序规则', '迁移校验'],
    myCompletion: 0,
  },
  {
    id: 'mig-pk-conflict',
    title: '迁移中的主键冲突',
    scenario: 'migrate',
    difficulty: 3,
    minutes: 40,
    db: 'MySQL + PostgreSQL',
    summary: '目标库已有部分数据，直接迁移会主键冲突，要求完成幂等迁移。',
    env: 'MySQL 8.4 + PostgreSQL · 迁移拓扑',
    knowledgePoints: ['主键冲突', '幂等迁移', '校验和'],
    myCompletion: 0,
  },
  {
    id: 'mig-drop-rows',
    title: '静默丢失的 12 行',
    scenario: 'migrate',
    difficulty: 3,
    minutes: 35,
    db: 'MySQL + PostgreSQL',
    summary: '导入工具静默跳过了部分行，目标行数少于源端，要求定位并修复。',
    env: 'MySQL 8.4 + PostgreSQL · 迁移拓扑',
    knowledgePoints: ['行数校验', '导入模式', '错误日志'],
    myCompletion: 0,
  },
  {
    id: 'mig-timezone',
    title: '迁移后时间整体偏移 8 小时',
    scenario: 'migrate',
    difficulty: 4,
    minutes: 45,
    db: 'MySQL + PostgreSQL',
    summary: '迁移后所有 created_at 偏移 8 小时，定位时区处理问题并修复目标数据。',
    env: 'MySQL 8.4 + PostgreSQL · 迁移拓扑',
    knowledgePoints: ['时区', 'timestamp 与 timestamptz', '连接参数'],
    myCompletion: 0,
  },
  {
    id: 'perf-slow-query',
    title: '慢查询排查与索引优化',
    scenario: 'perf',
    difficulty: 3,
    minutes: 35,
    db: 'MySQL 8.4',
    summary: '一条订单查询耗时超过 800ms，用 EXPLAIN 定位原因并优化到 50ms 以内。',
    env: 'MySQL 8.4 · 单节点（慢日志开启）',
    knowledgePoints: ['EXPLAIN', '索引', '慢日志'],
    myCompletion: 0,
  },
  {
    id: 'perf-lock-wait',
    title: '锁等待与阻塞会话',
    scenario: 'perf',
    difficulty: 3,
    minutes: 30,
    db: 'MySQL 8.4',
    summary: '业务写入被卡住，定位阻塞源会话并恢复业务。',
    env: 'MySQL 8.4 · 单节点',
    knowledgePoints: ['锁等待', 'information_schema', 'KILL 会话'],
    myCompletion: 0,
  },
  {
    id: 'ops-disk-full',
    title: '磁盘写满后的实例恢复',
    scenario: 'perf',
    difficulty: 3,
    minutes: 30,
    db: 'PostgreSQL',
    summary: '磁盘被临时文件写满导致写入失败，清理空间并恢复实例可用。',
    env: 'PostgreSQL · 单节点',
    knowledgePoints: ['磁盘使用', '临时文件', 'binlog/WAL 清理'],
    myCompletion: 0,
  },
  {
    id: 'sec-least-privilege',
    title: '为只读报表账号配置最小权限',
    scenario: 'security',
    difficulty: 2,
    minutes: 25,
    db: 'PostgreSQL',
    summary: '创建一个只能读取 invoices 指定列、不能写入的账号，并验证它无法访问其他表。',
    env: 'PostgreSQL · 单节点',
    knowledgePoints: ['GRANT', 'REVOKE', '列级权限'],
    myCompletion: 0,
  },
  {
    id: 'rep-sql-thread-stopped',
    title: '从库 SQL 线程已停止',
    scenario: 'replication',
    difficulty: 3,
    minutes: 35,
    db: 'MySQL 8.4',
    summary: '从库复制中断，SHOW REPLICA STATUS 报错，请定位原因并恢复复制。',
    env: 'MySQL 8.4 · 一主一从',
    knowledgePoints: ['SHOW REPLICA STATUS', '复制线程', '从库修复'],
    myCompletion: 0,
  },
  {
    id: 'rep-lag',
    title: '从库延迟越来越大',
    scenario: 'replication',
    difficulty: 3,
    minutes: 35,
    db: 'MySQL 8.4',
    summary: '从库复制延迟持续升高，排查原因并把延迟恢复到 1 秒以内。',
    env: 'MySQL 8.4 · 一主一从',
    knowledgePoints: ['复制延迟', '并行复制', 'SOURCE_DELAY'],
    myCompletion: 0,
  },
  {
    id: 'rep-master-crash',
    title: '主库宕机后的数据完整性检查',
    scenario: 'replication',
    difficulty: 4,
    minutes: 40,
    db: 'MySQL 8.4',
    summary: '主库异常退出，重启后核对主从数据一致性并补齐差异。',
    env: 'MySQL 8.4 · 一主一从',
    knowledgePoints: ['崩溃恢复', '数据比对', 'checksum'],
    myCompletion: 0,
  },
];

export function findLab(id: string): Lab | undefined {
  return labs.find((l) => l.id === id);
}

export interface CaseEntry {
  slug: string;
  title: string;
  symptom: string;
  scenario: ModuleKind;
  labId: string;
}

export const cases: CaseEntry[] = [
  { slug: 'table-wiped', title: '整表被清空了', symptom: '一条没有 WHERE 的 DELETE 删掉了全部数据，怎么恢复？', scenario: 'backup', labId: 'backup-delete-no-where' },
  { slug: 'no-where-update', title: '全表被改成错的值', symptom: 'UPDATE 忘了写条件，所有订单状态都变成同一个值。', scenario: 'backup', labId: 'backup-no-where-update' },
  { slug: 'charset-garbled', title: '迁移后中文变成乱码', symptom: 'MySQL 迁到 PostgreSQL，文本列读出来是问号和乱码。', scenario: 'migrate', labId: 'mig-charset' },
  { slug: 'pk-conflict', title: '迁移报主键冲突', symptom: '目标库已有数据，导入时 Duplicate entry 主键冲突。', scenario: 'migrate', labId: 'mig-pk-conflict' },
  { slug: 'replication-lag', title: '从库数据越来越旧', symptom: '主库查得到的数据，从库过了很久才出现。', scenario: 'replication', labId: 'rep-lag' },
  { slug: 'disk-full', title: '磁盘写满了', symptom: '写入全部失败：No space left on device，实例还能救吗？', scenario: 'perf', labId: 'ops-disk-full' },
];

export interface CheckpointDef {
  id: string;
  title: string;
  weight: number;
  hint: string;
}

export const checkpointsOfT2: CheckpointDef[] = [
  {
    id: 'backup-file-exists',
    title: '备份文件已生成',
    weight: 0.25,
    hint: '在 /workspace/backup 下生成一份逻辑备份文件，例如：mysqldump -u root -p app invoices > /workspace/backup/invoices.sql',
  },
  {
    id: 'row-count-restored',
    title: '订单数据已恢复',
    weight: 0.5,
    hint: '备份完成后把数据导回去：mysql -u root -p app < /workspace/backup/invoices.sql，再执行 SELECT COUNT(*) FROM invoices 确认是 528 行。',
  },
  {
    id: 'index-intact',
    title: '恢复后索引完整',
    weight: 0.25,
    hint: '执行 SHOW INDEX FROM invoices，确认 idx_customer_id 索引仍在；没有的话用 ALTER TABLE 重建。',
  },
];

export const genericCheckpoints: CheckpointDef[] = [
  {
    id: 'g-1',
    title: '完成第一次有效操作',
    weight: 0.4,
    hint: '先观察环境并执行一次与实验目标相关的操作。',
  },
  {
    id: 'g-2',
    title: '完成主要目标操作',
    weight: 0.35,
    hint: '根据任务说明完成核心步骤，操作后会自动判定。',
  },
  {
    id: 'g-3',
    title: '验证结果符合要求',
    weight: 0.25,
    hint: '再次检查数据或结构，确认结果满足任务要求。',
  },
];

export function getCheckpoints(labId: string): CheckpointDef[] {
  return labId === DEMO_LAB_ID ? checkpointsOfT2 : genericCheckpoints;
}

export interface ProgressInput {
  labId: string;
  hasBackup: boolean;
  restored: boolean;
  indexChecked: boolean;
  opCount: number;
  hintUsed: Record<string, boolean>;
}

export interface ProgressItem extends CheckpointDef {
  met: boolean;
  hintUsed: boolean;
  contribution: number;
}

export interface ProgressResult {
  completion: number;
  items: ProgressItem[];
}

export function computeProgress(input: ProgressInput): ProgressResult {
  const cps = getCheckpoints(input.labId);
  const W = cps.reduce((s, c) => s + c.weight, 0);
  const isDemo = input.labId === DEMO_LAB_ID;
  const items: ProgressItem[] = cps.map((c) => {
    const met = isDemo
      ? c.id === 'backup-file-exists'
        ? input.hasBackup
        : c.id === 'row-count-restored'
          ? input.restored
          : input.indexChecked
      : c.id === 'g-1'
        ? input.opCount >= 1
        : c.id === 'g-2'
          ? input.opCount >= 2
          : input.opCount >= 3;
    const hintUsed = !!input.hintUsed[c.id];
    const p = hintUsed ? 0.5 : 1;
    const contribution = met ? (100 * c.weight * p) / W : 0;
    return { ...c, met, hintUsed, contribution };
  });
  const completion = Math.round(items.reduce((s, i) => s + i.contribution, 0) * 10) / 10;
  return { completion, items };
}

export interface ScenarioStep {
  title: string;
  desc: string;
}

export function scenarioStepsFor(lab: Lab): ScenarioStep[] {
  const summary = lab.summary.replace('${invoices}', 'invoices');
  if (lab.id === DEMO_LAB_ID) {
    return [
      { title: '准备环境', desc: '创建 MySQL 8.4 沙箱容器，建立 invoices 表并灌入 528 行订单数据。' },
      { title: '注入故障', desc: '一条没有 WHERE 条件的 DELETE 被执行，invoices 表的数据被清空。' },
      { title: '你来操作', desc: '先逻辑备份，再还原数据，并确认索引与结构完整。备份文件放在 /workspace/backup。' },
      { title: '实时校验', desc: '平台在只读事务里持续判定 3 个检查点，完成度随你的每一步操作实时更新。' },
    ];
  }
  return [
    { title: '准备环境', desc: `创建独立沙箱：${lab.env}，按实验包初始化数据与目标状态。` },
    { title: '开始操作', desc: summary },
    { title: '观察反馈', desc: '每次在 SQL 工作台或终端操作后，平台自动判定检查点并更新完成度。' },
    { title: '实时校验', desc: '完成度达到 100% 自动完成；也可以随时点击“立即检查”查看当前进度。' },
  ];
}

export interface SqlResult {
  columns: string[];
  rows: (string | number)[][];
  elapsedMs: number;
  affected?: number;
  error?: string;
}

export function runMockSql(sql: string, restored = true): SqlResult {
  const s = sql.trim().replace(/;+\s*$/, '');
  const elapsedMs = 8 + Math.floor(Math.random() * 30);
  if (!s) return { columns: [], rows: [], elapsedMs: 0, error: '空语句' };
  if (/^show\s+databases/i.test(s)) {
    return {
      columns: ['Database'],
      rows: [['app'], ['information_schema'], ['mysql'], ['performance_schema']],
      elapsedMs,
    };
  }
  if (/^show\s+index/i.test(s)) {
    return {
      columns: ['Key_name', 'Column_name', 'Non_unique'],
      rows: [
        ['PRIMARY', 'id', 0],
        ['idx_customer_id', 'customer_id', 1],
      ],
      elapsedMs,
    };
  }
  if (/^explain/i.test(s)) {
    return {
      columns: ['id', 'select_type', 'table', 'type', 'key', 'rows', 'Extra'],
      rows: [['1', 'SIMPLE', 'invoices', 'range', 'idx_customer_id', '120', 'Using index']],
      elapsedMs,
    };
  }
  if (/count\s*\(/i.test(s)) {
    return { columns: ['COUNT(*)'], rows: [[restored ? 528 : 0]], elapsedMs };
  }
  if (/^(select|with)/i.test(s)) {
    return {
      columns: ['id', 'customer_id', 'amount', 'status'],
      rows: restored
        ? [
            [1, 101, '128.00', 'paid'],
            [2, 102, '59.90', 'pending'],
            [3, 103, '430.00', 'shipped'],
          ]
        : [],
      elapsedMs,
    };
  }
  if (/^(insert|update|delete)/i.test(s)) {
    return { columns: [], rows: [], elapsedMs, affected: 1 };
  }
  return {
    columns: [],
    rows: [],
    elapsedMs,
    error: "1064 (42000): You have an error in your SQL syntax; check the manual near '...'",
  };
}

export interface SqlAnalysis {
  statement: string;
  target: string;
  writesBinlog: boolean;
  rollbackable: boolean;
  lock: string;
  note: string;
}

export function analyzeSql(sql: string): SqlAnalysis {
  const s = sql.trim().replace(/;+\s*$/, '');
  const upper = s.toUpperCase();
  const targetMatch = s.match(/(?:FROM|INTO|UPDATE|TABLE)\s+([`\w.]+)/i);
  const target = targetMatch ? targetMatch[1].replace(/`/g, '') : '—';
  if (/^(EXPLAIN)/.test(upper)) {
    return { statement: 'EXPLAIN', target, writesBinlog: false, rollbackable: true, lock: '无', note: '执行计划查询，只读，不会真正执行语句。' };
  }
  if (/^SHOW/.test(upper)) {
    return { statement: 'SHOW', target: '—', writesBinlog: false, rollbackable: true, lock: '无', note: '元数据查询，只读。' };
  }
  if (/^(SELECT|WITH)/.test(upper)) {
    return { statement: 'SELECT', target, writesBinlog: false, rollbackable: true, lock: '无（MVCC 一致性读）', note: '普通 SELECT 是快照读，不加锁、不写 binlog，不影响业务写入。' };
  }
  if (/^INSERT/.test(upper)) {
    return { statement: 'INSERT', target, writesBinlog: true, rollbackable: true, lock: '插入意向锁 + 行 X 锁', note: '事务内可 ROLLBACK；提交后写入 binlog，可用于时间点恢复。' };
  }
  if (/^UPDATE/.test(upper)) {
    return { statement: 'UPDATE', target, writesBinlog: true, rollbackable: true, lock: '行 X 锁（WHERE 未命中索引时退化为全表扫描）', note: '事务内可 ROLLBACK；注意 WHERE 条件，没有条件会更新整表。' };
  }
  if (/^DELETE/.test(upper)) {
    return { statement: 'DELETE', target, writesBinlog: true, rollbackable: true, lock: '行 X 锁', note: '事务内可 ROLLBACK；没有 WHERE 条件会删除整表所有行。' };
  }
  if (/^(CREATE|ALTER|DROP|TRUNCATE|RENAME)/.test(upper)) {
    return { statement: 'DDL', target, writesBinlog: true, rollbackable: false, lock: '元数据锁 MDL（会阻塞并发查询）', note: 'DDL 会隐式提交当前事务，不能通过 ROLLBACK 撤销，只能靠备份恢复。' };
  }
  return { statement: 'OTHER', target, writesBinlog: false, rollbackable: false, lock: '—', note: '未识别的语句类型。' };
}

export interface ExplainInfo {
  accessType: string;
  index: string;
  scannedRows: number;
  filteredPercent: number;
  cost: number;
}

export const explainInfo: ExplainInfo = {
  accessType: 'range',
  index: 'idx_customer_id',
  scannedRows: 120,
  filteredPercent: 100,
  cost: 28.4,
};

export interface TerminalFile {
  path: string;
  size: string;
  modified: string;
}

export function runMockCommand(cmd: string, restored = true): { output: string; newFile?: TerminalFile } {
  const c = cmd.trim();
  if (!c) return { output: '' };
  if (c === 'help') {
    return { output: '可用命令（原型模拟）：ls、cat、mysqldump、mysql、whoami' };
  }
  if (c === 'whoami') return { output: 'student' };
  if (c === 'ls' || c === 'ls /workspace') return { output: 'backup' };
  if (c === 'ls /workspace/backup') return { output: 'invoices.sql' };
  if (c.startsWith('mysqldump') && c.includes('>')) {
    const target = c.split('>')[1].trim();
    return { output: '', newFile: { path: target.replace('/workspace/', ''), size: '48.2 KB', modified: '刚刚' } };
  }
  if (c.startsWith('mysql') && c.includes('<') && c.includes('.sql')) {
    return { output: '还原完成：invoices 已导入 528 行，耗时 0.42 秒' };
  }
  if (c.startsWith('mysql') && c.includes('count')) {
    return { output: `+----------+\n| COUNT(*) |\n+----------+\n|      ${restored ? 528 : 0} |\n+----------+` };
  }
  if (c.startsWith('cat ')) {
    return { output: '-- MySQL dump 10.13  Distrib 8.4\n-- Host: primary  Database: app\n...' };
  }
  return { output: `bash: ${c.split(' ')[0]}: command not found` };
}

export interface RecordRow {
  id: string;
  labId: string;
  title: string;
  scenario: ModuleKind;
  completion: number;
  status: '已完成' | '已结束' | '超时';
  duration: string;
  at: string;
}

export const myRecords: RecordRow[] = [
  { id: '127', labId: 'backup-delete-no-where', title: '误删订单后的恢复', scenario: 'backup', completion: 40, status: '已结束', duration: '12 分 08 秒', at: '12-28 20:10' },
  { id: '126', labId: 'er-order-design', title: '订单库设计与建表', scenario: 'design', completion: 100, status: '已完成', duration: '18 分 42 秒', at: '12-28 19:30' },
  { id: '125', labId: 'backup-drop-table', title: '误删表之后', scenario: 'backup', completion: 100, status: '已完成', duration: '22 分 15 秒', at: '12-27 21:05' },
  { id: '124', labId: 'er-normalize-3nf', title: '库表规范化与索引设计', scenario: 'design', completion: 50, status: '超时', duration: '40 分 00 秒', at: '12-27 20:12' },
];

export const topologyMetrics = {
  connections: 3,
  maxConnections: 151,
  qps: 12,
  diskPercent: 23,
  binlog: 'ON',
  rowCount: 528,
  tableSizeMb: 0.4,
  engine: 'MySQL 8.4',
  container: 'dtp-a128-primary',
};

export const replicationMetrics = {
  ioRunning: true,
  sqlRunning: true,
  lagSeconds: 0.3,
  sourcePos: 'mysql-bin.000003 / 1542',
  serverId: { master: 1, replica: 2 },
};

export const migrationMapping = [
  { from: 'VARCHAR(64)', to: 'character varying(64)' },
  { from: 'DATETIME', to: 'timestamp' },
  { from: 'INT AUTO_INCREMENT', to: 'integer GENERATED BY DEFAULT AS IDENTITY' },
];

export const initialFiles: TerminalFile[] = [{ path: 'notes.txt', size: '312 B', modified: '10:05' }];

export interface UserRow {
  username: string;
  registeredAt: string;
  attempts: number;
  status: '正常' | '已禁用';
}

export const adminUsers: UserRow[] = [
  { username: '20240102', registeredAt: '2026-11-02', attempts: 8, status: '正常' },
  { username: 'zhangwei', registeredAt: '2026-11-15', attempts: 3, status: '正常' },
  { username: 'ops_li', registeredAt: '2026-11-20', attempts: 12, status: '正常' },
  { username: 'test01', registeredAt: '2026-12-01', attempts: 0, status: '已禁用' },
];
