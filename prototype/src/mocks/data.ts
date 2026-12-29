export type TaskStatus = 'not_started' | 'in_progress' | 'done' | 'failed';

export interface TaskCard {
  id: string;
  title: string;
  difficulty: number;
  minutes: number;
  status: TaskStatus;
  score?: number;
  summary: string;
  env: string;
  knowledgePoints: string[];
}

export interface Chapter {
  id: string;
  title: string;
  locked: boolean;
  lockedReason?: string;
  tasks: TaskCard[];
}

export interface CheckpointDef {
  id: string;
  title: string;
  weight: number;
  hint: string;
}

export const chapters: Chapter[] = [
  {
    id: 'c1',
    title: '第一章 数据库设计',
    locked: false,
    tasks: [
      {
        id: 't1',
        title: '订单库设计与建表',
        difficulty: 2,
        minutes: 30,
        status: 'done',
        score: 92,
        summary: '为客户、订单、订单明细三张表完成 ER 设计，生成 MySQL 建表语句并在沙箱中创建。',
        env: 'MySQL 8.4 · 单节点',
        knowledgePoints: ['ER 建模', '主外键', '规范化'],
      },
      {
        id: 't0',
        title: '库表规范化与索引设计',
        difficulty: 3,
        minutes: 40,
        status: 'not_started',
        summary: '给定一张未规范化的宽表，拆分为符合 3NF 的表结构，并为高频查询设计索引。',
        env: 'PostgreSQL · 单节点',
        knowledgePoints: ['3NF', '函数依赖', '索引选择'],
      },
    ],
  },
  {
    id: 'c2',
    title: '第二章 备份与还原',
    locked: false,
    tasks: [
      {
        id: 't2',
        title: '误删订单后的恢复',
        difficulty: 2,
        minutes: 45,
        status: 'not_started',
        summary:
          '${invoices} 表被误执行了无 WHERE 条件的 DELETE，请先用逻辑备份保存当前状态，再从备份中恢复数据并保持索引完整。',
        env: 'MySQL 8.4 · 单节点 · 工作目录 /workspace',
        knowledgePoints: ['mysqldump', '备份还原', '索引恢复'],
      },
      {
        id: 't3',
        title: '时间点恢复：binlog 回放',
        difficulty: 4,
        minutes: 50,
        status: 'not_started',
        summary: 'order_items 表在 10:15 被误改，要求恢复到 10:14:59 的一致性状态。',
        env: 'MySQL 8.4 · 单节点（binlog 开启）',
        knowledgePoints: ['binlog', '时间点恢复', 'mysqlbinlog'],
      },
    ],
  },
  {
    id: 'c3',
    title: '第三章 迁移与主从复制',
    locked: true,
    lockedReason: '需先完成第二章的全部任务：误删订单后的恢复、时间点恢复：binlog 回放',
    tasks: [
      {
        id: 't4',
        title: 'MySQL 到 PostgreSQL 的数据迁移',
        difficulty: 4,
        minutes: 50,
        status: 'not_started',
        summary: '把 app 库迁移到 PostgreSQL 目标库，处理字符集、主键冲突与时区差异。',
        env: 'MySQL 8.4 + PostgreSQL · 迁移拓扑',
        knowledgePoints: ['类型映射', '字符集', '时区'],
      },
      {
        id: 't5',
        title: '主从复制中断排查',
        difficulty: 3,
        minutes: 40,
        status: 'not_started',
        summary: '从库复制线程停止，数据落后主库，排查原因并恢复复制到延迟为 0。',
        env: 'MySQL 8.4 · 一主一从',
        knowledgePoints: ['SHOW REPLICA STATUS', '复制线程', '从库重建'],
      },
    ],
  },
];

export function findTask(id: string): TaskCard | undefined {
  for (const c of chapters) {
    const t = c.tasks.find((x) => x.id === id);
    if (t) return t;
  }
  return undefined;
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
    hint: '检查恢复后的行数是否与故障前一致；逻辑备份中若带 --add-drop-table，还原前要先确认当前表数据。',
  },
  {
    id: 'index-intact',
    title: '恢复后索引完整',
    weight: 0.25,
    hint: '还原后执行 SHOW INDEX FROM invoices，确认原表上的 idx_customer_id 索引仍存在。',
  },
];

export interface SqlResult {
  columns: string[];
  rows: (string | number)[][];
  elapsedMs: number;
  affected?: number;
  error?: string;
}

export function runMockSql(sql: string): SqlResult {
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
      columns: ['id', 'select_type', 'table', 'type', 'rows', 'Extra'],
      rows: [['1', 'SIMPLE', 'invoices', 'range', '120', 'Using index']],
      elapsedMs,
    };
  }
  if (/count\s*\(/i.test(s)) {
    return { columns: ['COUNT(*)'], rows: [[528]], elapsedMs };
  }
  if (/^(select|with)/i.test(s)) {
    return {
      columns: ['id', 'customer_id', 'amount', 'status'],
      rows: [
        [1, 101, '128.00', 'paid'],
        [2, 102, '59.90', 'pending'],
        [3, 103, '430.00', 'shipped'],
      ],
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

export interface TerminalFile {
  path: string;
  size: string;
  modified: string;
}

export function runMockCommand(cmd: string): { output: string; newFile?: TerminalFile } {
  const c = cmd.trim();
  if (!c) return { output: '' };
  if (c === 'help') {
    return {
      output: '可用命令（原型模拟）：ls、cat、mysqldump、mysql、whoami',
    };
  }
  if (c === 'whoami') return { output: 'student' };
  if (c === 'ls' || c === 'ls /workspace') return { output: 'backup' };
  if (c === 'ls /workspace/backup') return { output: 'invoices.sql' };
  if (c.startsWith('mysqldump') && c.includes('>')) {
    const target = c.split('>')[1].trim();
    return {
      output: '',
      newFile: { path: target.replace('/workspace/', ''), size: '48.2 KB', modified: '刚刚' },
    };
  }
  if (c.startsWith('mysql') && c.includes('count')) {
    return { output: '+----------+\n| COUNT(*) |\n+----------+\n|      528 |\n+----------+' };
  }
  if (c.startsWith('cat ')) {
    return { output: '-- MySQL dump 10.13  Distrib 8.4\n-- Host: primary  Database: app\n...' };
  }
  return { output: `bash: ${c.split(' ')[0]}: command not found` };
}

export interface GradeRow {
  key: string;
  studentNo: string;
  name: string;
  attempt: string;
  score: number;
  passed: boolean;
  hintUsed: boolean;
  submittedAt: string;
}

export const gradeRows: GradeRow[] = [
  { key: '1', studentNo: '20240101', name: '陈明', attempt: '误删订单后的恢复', score: 100, passed: true, hintUsed: false, submittedAt: '12-29 10:12' },
  { key: '2', studentNo: '20240102', name: '李雪', attempt: '误删订单后的恢复', score: 75, passed: true, hintUsed: true, submittedAt: '12-29 10:15' },
  { key: '3', studentNo: '20240103', name: '王浩', attempt: '误删订单后的恢复', score: 40, passed: false, hintUsed: false, submittedAt: '12-29 10:20' },
  { key: '4', studentNo: '20240104', name: '赵敏', attempt: '误删订单后的恢复', score: 100, passed: true, hintUsed: false, submittedAt: '12-29 10:08' },
  { key: '5', studentNo: '20240105', name: '周杰', attempt: '误删订单后的恢复', score: 0, passed: false, hintUsed: false, submittedAt: '12-29 10:32' },
];

export interface ResultCheckpoint {
  id: string;
  title: string;
  weight: number;
  passed: boolean;
  hintUsed: boolean;
  hint: string;
}

export const resultCheckpoints: ResultCheckpoint[] = [
  { id: 'backup-file-exists', title: '备份文件已生成', weight: 0.25, passed: true, hintUsed: false, hint: checkpointsOfT2[0].hint },
  { id: 'row-count-restored', title: '订单数据已恢复', weight: 0.5, passed: true, hintUsed: false, hint: checkpointsOfT2[1].hint },
  { id: 'index-intact', title: '恢复后索引完整', weight: 0.25, passed: false, hintUsed: false, hint: checkpointsOfT2[2].hint },
];

export const initialFiles: TerminalFile[] = [
  { path: 'backup/invoices.sql', size: '48.2 KB', modified: '10:21' },
  { path: 'notes.txt', size: '312 B', modified: '10:05' },
];
