import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Background, Controls, Handle, MarkerType, MiniMap, Position, ReactFlow, ReactFlowProvider,
  addEdge, useEdgesState, useNodesState,
  type Connection, type Edge, type Node, type NodeProps, type OnNodeDrag,
} from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import {
  Alert, App, AutoComplete, Button, Card, Checkbox, Divider, Input, Modal, Select, Space, Tag, Tooltip, Typography,
} from 'antd';
import { toPng, toSvg } from 'html-to-image';
import { api, postJson, putJson } from '../api';

type ErColumn = {
  name: string;
  type: string;
  nullable?: boolean;
  primaryKey?: boolean;
  unique?: boolean;
  autoIncrement?: boolean;
  default?: string | number | boolean | null;
  comment?: string;
};
type ErIndex = { name?: string; columns: string[]; unique?: boolean };
type ErForeignKey = {
  name?: string;
  columns: string[];
  referencedTable: string;
  referencedColumns: string[];
  onDelete?: string;
  onUpdate?: string;
};
type ErTable = { name: string; comment?: string; columns: ErColumn[]; indexes?: ErIndex[]; foreignKeys?: ErForeignKey[] };
type ErModel = { tables: ErTable[] };

type TableNodeData = { table: ErTable; issues: string[]; fkColumns: Set<string> };
type TableNodeType = Node<TableNodeData, 'table'>;

const KNOWN_TYPES = [
  'int', 'integer', 'bigint', 'smallint', 'tinyint', 'boolean', 'bool',
  'decimal', 'numeric', 'double', 'float', 'varchar', 'char', 'text',
  'date', 'datetime', 'timestamp', 'timestamptz', 'json', 'jsonb', 'uuid',
];
const TYPE_OPTIONS = [
  'int', 'bigint', 'smallint', 'tinyint', 'boolean', 'decimal(10,2)', 'varchar(50)', 'varchar(255)',
  'char(1)', 'text', 'date', 'datetime', 'timestamp', 'timestamptz', 'json', 'uuid', 'double',
].map((t) => ({ value: t }));
const EMPTY_MODEL: ErModel = { tables: [] };
const MAX_HISTORY = 50;

function emptyTable(index: number): ErTable {
  return {
    name: `table_${index}`,
    columns: [
      { name: 'id', type: 'int', primaryKey: true, nullable: false, autoIncrement: true },
      { name: 'name', type: 'varchar(50)', nullable: false },
    ],
    indexes: [],
    foreignKeys: [],
  };
}

function clone<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

/** 服务端保存会拒绝的硬错误（空名/重名/空列）。校验提示里的“建议类”问题不在此列。 */
function serverBlockingError(model: ErModel): string | null {
  const names = new Set<string>();
  for (const t of model.tables) {
    if (!t.name.trim()) return '存在未命名的表';
    const key = t.name.trim().toLowerCase();
    if (names.has(key)) return `表名重复：${t.name}`;
    names.add(key);
    if (t.columns.length === 0) return `表 ${t.name} 至少需要一列`;
    const colNames = new Set<string>();
    for (const c of t.columns) {
      if (!c.name.trim()) return `表 ${t.name} 有列未命名`;
      if (!c.type.trim()) return `表 ${t.name} 列 ${c.name} 缺少类型`;
      const ck = c.name.trim().toLowerCase();
      if (colNames.has(ck)) return `表 ${t.name} 列名重复：${c.name}`;
      colNames.add(ck);
    }
  }
  return null;
}

/** 校验提示（F-05-05）：无主键、命名重复、类型不规范、孤立实体、M:N 未拆解、可能传递依赖。不阻止保存。 */
function validateModel(model: ErModel): { table: string; message: string }[] {
  const issues: { table: string; message: string }[] = [];
  const byName = new Map<string, ErTable>();
  const seenTables = new Set<string>();
  for (const t of model.tables) {
    const key = t.name.trim().toLowerCase();
    if (!t.name.trim()) issues.push({ table: t.name, message: '存在未命名的表' });
    if (key && seenTables.has(key)) issues.push({ table: t.name, message: `表名重复：${t.name}` });
    if (key) seenTables.add(key);
    if (!byName.has(t.name)) byName.set(t.name, t);
  }
  const referenced = new Set<string>();
  for (const t of model.tables) {
    for (const fk of t.foreignKeys ?? []) referenced.add(fk.referencedTable);
  }
  for (const t of model.tables) {
    if (!t.columns || t.columns.length === 0) {
      issues.push({ table: t.name, message: `表 ${t.name} 至少需要一列` });
      continue;
    }
    if (!t.columns.some((c) => c.primaryKey)) {
      issues.push({ table: t.name, message: `表 ${t.name} 没有主键` });
    }
    const seenCols = new Set<string>();
    for (const c of t.columns) {
      const ck = c.name.trim().toLowerCase();
      if (!c.name.trim()) issues.push({ table: t.name, message: `表 ${t.name} 存在未命名列` });
      else if (seenCols.has(ck)) issues.push({ table: t.name, message: `表 ${t.name} 列名重复：${c.name}` });
      seenCols.add(ck);
      const base = (c.type ?? '').split('(')[0].trim().toLowerCase();
      if (!KNOWN_TYPES.includes(base)) {
        issues.push({ table: t.name, message: `表 ${t.name} 列 ${c.name} 类型不规范：${c.type || '(空)'}` });
      }
    }
    const hasOutgoing = (t.foreignKeys ?? []).length > 0;
    const hasIncoming = referenced.has(t.name);
    if (!hasOutgoing && !hasIncoming && model.tables.length > 1) {
      issues.push({ table: t.name, message: `表 ${t.name} 是孤立实体（没有任何外键关联）` });
    }
    // 可能传递依赖：本表有 FK → 被引用表的非主键列名又出现在本表的非键列中
    for (const fk of t.foreignKeys ?? []) {
      const ref = byName.get(fk.referencedTable);
      if (!ref) {
        issues.push({ table: t.name, message: `表 ${t.name} 的外键引用了不存在的表 ${fk.referencedTable}` });
        continue;
      }
      const refKeyNames = new Set(ref.columns.filter((c) => c.primaryKey).map((c) => c.name.toLowerCase()));
      for (const rc of ref.columns) {
        const rcName = rc.name.toLowerCase();
        if (refKeyNames.has(rcName)) continue;
        if (fk.referencedColumns.some((x) => x.toLowerCase() === rcName)) continue;
        if (t.columns.some((c) => c.name.toLowerCase() === rcName && !fk.columns.some((f) => f.toLowerCase() === rcName))) {
          issues.push({ table: t.name, message: `表 ${t.name} 可能传递依赖：携带了 ${ref.name}.${rc.name} 的冗余列` });
        }
      }
    }
  }
  // M:N 未拆解启发：两张表之间存在双向直接外键
  for (const t of model.tables) {
    for (const fk of t.foreignKeys ?? []) {
      const other = byName.get(fk.referencedTable);
      if (!other) continue;
      if (t.name < other.name && (other.foreignKeys ?? []).some((f) => f.referencedTable === t.name)) {
        issues.push({ table: t.name, message: `表 ${t.name} 与 ${other.name} 双向外键，可能 M:N 关系未拆解出中间表` });
      }
    }
  }
  return issues;
}

function TableNode({ data, selected }: NodeProps<TableNodeType>) {
  const table = data.table;
  const issues = data.issues;
  return (
    <div
      style={{
        minWidth: 200,
        background: '#0E2830',
        border: `1px solid ${issues.length ? '#faad14' : selected ? '#5CE1E6' : 'rgba(255,255,255,0.2)'}`,
        borderRadius: 8,
        boxShadow: selected ? '0 0 0 2px rgba(92,225,230,0.4)' : '0 4px 12px rgba(0,0,0,0.35)',
        overflow: 'hidden',
      }}
    >
      <Handle type="target" position={Position.Left} style={{ background: '#5CE1E6' }} />
      <div style={{ padding: '6px 10px', background: '#123B45', fontWeight: 600, fontSize: 13, display: 'flex', justifyContent: 'space-between' }}>
        <span>{table.name || '(未命名)'}</span>
        {issues.length > 0 && <span title={issues.join('\n')} style={{ color: '#faad14' }}>!</span>}
      </div>
      <div style={{ padding: '4px 8px', fontSize: 12 }}>
        {table.columns.map((c, i) => (
          <div key={`${c.name}-${i}`} style={{ display: 'flex', justifyContent: 'space-between', gap: 12, padding: '1px 0' }}>
            <span style={{ whiteSpace: 'nowrap' }}>
              {c.primaryKey && <Tag color="gold" style={{ marginRight: 4, lineHeight: '16px', fontSize: 10 }}>PK</Tag>}
              {data.fkColumns.has(c.name) && <Tag color="blue" style={{ marginRight: 4, lineHeight: '16px', fontSize: 10 }}>FK</Tag>}
              {c.unique && !c.primaryKey && <Tag color="purple" style={{ marginRight: 4, lineHeight: '16px', fontSize: 10 }}>UQ</Tag>}
              {c.name || '(未命名)'}
            </span>
            <span style={{ color: 'rgba(255,255,255,0.55)' }}>{c.type}</span>
          </div>
        ))}
      </div>
      <Handle type="source" position={Position.Right} style={{ background: '#5CE1E6' }} />
    </div>
  );
}

const nodeTypes = { table: TableNode };

function ErCanvasInner({
  attemptId,
  operable,
  role,
  dbEngine,
  onExecuteDdl,
}: {
  attemptId: number;
  operable: boolean;
  role: string;
  dbEngine: string;
  onExecuteDdl: (ddl: string) => Promise<void>;
}) {
  const { message, modal } = App.useApp();
  const [model, setModel] = useState<ErModel>(EMPTY_MODEL);
  const [version, setVersion] = useState(0);
  const [locked, setLocked] = useState(false);
  const [loading, setLoading] = useState(true);
  const [selected, setSelected] = useState<string | null>(null);
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const [lastSavedAt, setLastSavedAt] = useState<string | null>(null);
  const [ddl, setDdl] = useState<string | null>(null);
  const [ddlEngine, setDdlEngine] = useState<'mysql' | 'postgresql'>('mysql');
  const [ddlOpen, setDdlOpen] = useState(false);
  const [ddlBusy, setDdlBusy] = useState(false);
  const [pendingImport, setPendingImport] = useState<ErModel | null>(null);
  const [historyTick, setHistoryTick] = useState(0);

  const wrapperRef = useRef<HTMLDivElement | null>(null);
  const [nodes, setNodes, onNodesChange] = useNodesState<TableNodeType>([]);
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge>([]);
  const positionsRef = useRef<Record<string, { x: number; y: number }>>({});
  const lastSavedJson = useRef<string>('');
  const historyRef = useRef<{ past: ErModel[]; future: ErModel[] }>({ past: [], future: [] });
  const modelRef = useRef(model);
  modelRef.current = model;

  // 初始加载
  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const resp = await api<{ version: number; model: ErModel | null; locked?: boolean }>(`/api/v1/attempts/${attemptId}/er-model`);
        if (cancelled) return;
        const loaded = resp.model && Array.isArray(resp.model.tables) ? resp.model : EMPTY_MODEL;
        const normalized = clone(loaded);
        setModel(normalized);
        modelRef.current = normalized;
        setVersion(resp.version);
        setLocked(Boolean(resp.locked));
        lastSavedJson.current = JSON.stringify(normalized);
        setDirty(false);
      } catch (e) {
        if (!cancelled) message.error(e instanceof Error ? e.message : 'ER 模型加载失败');
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    // 位置从本地存储恢复（按尝试隔离）
    try {
      const raw = localStorage.getItem(`dtp-er-pos-${attemptId}`);
      if (raw) positionsRef.current = JSON.parse(raw) as Record<string, { x: number; y: number }>;
    } catch {
      positionsRef.current = {};
    }
    return () => {
      cancelled = true;
    };
  }, [attemptId, message]);

  // 计算校验问题与节点/边
  const issues = useMemo(() => validateModel(model), [model]);
  const issuesByTable = useMemo(() => {
    const map = new Map<string, string[]>();
    for (const i of issues) {
      const list = map.get(i.table) ?? [];
      list.push(i.message);
      map.set(i.table, list);
    }
    return map;
  }, [issues]);

  useEffect(() => {
    const nextNodes: TableNodeType[] = [];
    const cols = 3;
    model.tables.forEach((t, idx) => {
      const pos = positionsRef.current[t.name] ?? { x: (idx % cols) * 320, y: Math.floor(idx / cols) * 260 };
      const fkCols = new Set<string>();
      for (const fk of t.foreignKeys ?? []) fk.columns.forEach((c) => fkCols.add(c));
      nextNodes.push({
        id: t.name || `__unnamed_${idx}`,
        type: 'table',
        position: pos,
        data: { table: t, issues: issuesByTable.get(t.name) ?? [], fkColumns: fkCols },
      });
    });
    setNodes(nextNodes);

    const nextEdges: Edge[] = [];
    model.tables.forEach((t) => {
      (t.foreignKeys ?? []).forEach((fk, idx) => {
        if (!fk.referencedTable) return;
        if (!model.tables.some((x) => x.name === fk.referencedTable)) return;
        nextEdges.push({
          id: `${t.name}->${fk.referencedTable}:${idx}`,
          source: t.name,
          target: fk.referencedTable,
          label: `${fk.columns.join(',')} → ${fk.referencedColumns.join(',')}`,
          animated: false,
          style: { stroke: '#5CE1E6' },
          labelStyle: { fill: '#B8D6DB', fontSize: 11 },
          labelBgStyle: { fill: '#0E2830' },
          markerEnd: { type: MarkerType.ArrowClosed },
        });
      });
    });
    setEdges(nextEdges);
    // 依赖 historyTick 以在撤销/重做后刷新
  }, [model, issuesByTable, setNodes, setEdges, historyTick]);

  const applyModel = useCallback((next: ErModel, recordHistory = true) => {
    if (recordHistory) {
      historyRef.current.past.push(clone(modelRef.current));
      if (historyRef.current.past.length > MAX_HISTORY) historyRef.current.past.shift();
      historyRef.current.future = [];
      setHistoryTick((x) => x + 1);
    }
    setModel(next);
    modelRef.current = next;
  }, []);

  const undo = () => {
    const h = historyRef.current;
    if (h.past.length === 0) return;
    h.future.push(clone(modelRef.current));
    const prev = h.past.pop()!;
    setModel(prev);
    modelRef.current = prev;
    setHistoryTick((x) => x + 1);
  };
  const redo = () => {
    const h = historyRef.current;
    if (h.future.length === 0) return;
    h.past.push(clone(modelRef.current));
    const next = h.future.pop()!;
    setModel(next);
    modelRef.current = next;
    setHistoryTick((x) => x + 1);
  };

  const saveNow = useCallback(
    async (silent = false) => {
      if (!operable || locked) return false;
      const payload = modelRef.current;
      const blocking = serverBlockingError(payload);
      if (blocking) {
        if (!silent) message.warning(`无法保存：${blocking}`);
        return false;
      }
      setSaving(true);
      try {
        const resp = await putJson<{ version: number }>(`/api/v1/attempts/${attemptId}/er-model`, {
          model: payload,
          baseVersion: version,
        });
        setVersion(resp.version);
        lastSavedJson.current = JSON.stringify(payload);
        setDirty(false);
        setLastSavedAt(new Date().toLocaleTimeString());
        if (!silent) message.success(`已保存为版本 ${resp.version}`);
        return true;
      } catch (e) {
        const err = e as { message?: string };
        message.error(err.message ?? '保存失败');
        return false;
      } finally {
        setSaving(false);
      }
    },
    [attemptId, locked, message, operable, version],
  );

  // 自动保存：5 秒防抖（F-05-02）
  useEffect(() => {
    if (loading || !operable || locked) return;
    const json = JSON.stringify(model);
    if (json === lastSavedJson.current) {
      setDirty(false);
      return;
    }
    setDirty(true);
    if (serverBlockingError(model)) return;
    const timer = window.setTimeout(() => {
      void saveNow(true);
    }, 5000);
    return () => window.clearTimeout(timer);
  }, [model, loading, operable, locked, saveNow]);

  const onNodeDragStop: OnNodeDrag<TableNodeType> = useCallback((_evt, node) => {
    positionsRef.current[node.id] = { x: node.position.x, y: node.position.y };
    try {
      localStorage.setItem(`dtp-er-pos-${attemptId}`, JSON.stringify(positionsRef.current));
    } catch {
      // ignore
    }
  }, [attemptId]);

  const onConnect = useCallback(
    (conn: Connection) => {
      if (!conn.source || !conn.target || conn.source === conn.target) return;
      const src = modelRef.current.tables.find((t) => t.name === conn.source);
      const tgt = modelRef.current.tables.find((t) => t.name === conn.target);
      if (!src || !tgt) return;
      const srcCol = src.columns.find((c) => c.primaryKey)?.name ?? src.columns[0]?.name;
      const tgtCol = tgt.columns.find((c) => c.primaryKey)?.name ?? tgt.columns[0]?.name;
      if (!srcCol || !tgtCol) return;
      const next = clone(modelRef.current);
      const table = next.tables.find((t) => t.name === conn.source)!;
      table.foreignKeys = table.foreignKeys ?? [];
      table.foreignKeys.push({
        name: `fk_${conn.source}_${srcCol}`,
        columns: [srcCol],
        referencedTable: conn.target,
        referencedColumns: [tgtCol],
        onDelete: 'NO ACTION',
      });
      applyModel(next);
      setSelected(conn.source);
      setEdges((eds) => addEdge(conn, eds));
    },
    [applyModel, setEdges],
  );

  const selectedTable = model.tables.find((t) => t.name === selected) ?? null;
  const blockingError = serverBlockingError(model);

  const mutateSelected = (fn: (t: ErTable) => ErTable, rename?: { from: string; to: string }) => {
    if (!selectedTable) return;
    const next = clone(modelRef.current);
    const idx = next.tables.findIndex((t) => t.name === selected);
    if (idx < 0) return;
    next.tables[idx] = fn(next.tables[idx]);
    if (rename && rename.from !== rename.to && rename.to.trim()) {
      for (const t of next.tables) {
        for (const fk of t.foreignKeys ?? []) {
          if (fk.referencedTable === rename.from) fk.referencedTable = rename.to;
        }
      }
      const pos = positionsRef.current[rename.from];
      if (pos) {
        positionsRef.current[rename.to] = pos;
        delete positionsRef.current[rename.from];
      }
      setSelected(rename.to);
    }
    applyModel(next);
  };

  const addTable = () => {
    const next = clone(modelRef.current);
    let n = next.tables.length + 1;
    while (next.tables.some((t) => t.name === `table_${n}`)) n++;
    const t = emptyTable(n);
    next.tables.push(t);
    applyModel(next);
    setSelected(t.name);
  };

  const deleteTable = (name: string) => {
    modal.confirm({
      title: `删除表 ${name}？`,
      content: '删除后指向该表的外键引用会被同时移除，可用撤销恢复。',
      okText: '删除',
      okButtonProps: { danger: true },
      onOk: () => {
        const next = clone(modelRef.current);
        next.tables = next.tables.filter((t) => t.name !== name);
        for (const t of next.tables) {
          t.foreignKeys = (t.foreignKeys ?? []).filter((fk) => fk.referencedTable !== name);
        }
        applyModel(next);
        setSelected(null);
      },
    });
  };

  const generateDdl = async (engine: 'mysql' | 'postgresql' = ddlEngine) => {
    if (!operable && !locked) return;
    if (locked) {
      message.info('模型已锁定，无法生成新的 DDL');
      return;
    }
    setDdlEngine(engine);
    setDdlBusy(true);
    try {
      await saveNow(true);
      const resp = await postJson<{ engine: string; ddl: string }>(`/api/v1/attempts/${attemptId}/er-model/ddl`, { engine });
      setDdl(resp.ddl);
      setDdlOpen(true);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '生成 DDL 失败');
    } finally {
      setDdlBusy(false);
    }
  };

  const importFromSandbox = async () => {
    try {
      const resp = await postJson<{ version: number; model: ErModel }>(`/api/v1/attempts/${attemptId}/er-model/import`, { role });
      setVersion(resp.version);
      lastSavedJson.current = JSON.stringify(resp.model);
      setDirty(false);
      setPendingImport(resp.model);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '反向导入失败');
    }
  };

  const applyImport = (merge: boolean) => {
    if (!pendingImport) return;
    if (!merge) {
      const next = clone(pendingImport);
      historyRef.current.past.push(clone(modelRef.current));
      setModel(next);
      modelRef.current = next;
      setPendingImport(null);
      message.success('已用沙箱结构替换画布（自动保存中）');
      return;
    }
    const next = clone(modelRef.current);
    for (const t of pendingImport.tables) {
      if (!next.tables.some((x) => x.name === t.name)) next.tables.push(clone(t));
    }
    historyRef.current.past.push(clone(modelRef.current));
    setModel(next);
    modelRef.current = next;
    setPendingImport(null);
    message.success('已把沙箱中新增的表合并到画布（自动保存中）');
  };

  const download = (filename: string, content: string, mime: string) => {
    const blob = new Blob([content], { type: mime });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    a.click();
    URL.revokeObjectURL(url);
  };

  const exportImage = async (kind: 'png' | 'svg') => {
    if (!wrapperRef.current) return;
    try {
      const dataUrl = kind === 'png' ? await toPng(wrapperRef.current, { backgroundColor: '#081A20' }) : await toSvg(wrapperRef.current, { backgroundColor: '#081A20' });
      const a = document.createElement('a');
      a.href = dataUrl;
      a.download = `er-model.${kind}`;
      a.click();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '导出图片失败');
    }
  };

  const exportSql = async () => {
    try {
      await saveNow(true);
      const resp = await postJson<{ engine: string; ddl: string }>(`/api/v1/attempts/${attemptId}/er-model/ddl`, { engine: ddlEngine });
      download('schema.sql', resp.ddl, 'application/sql');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '导出 SQL 失败');
    }
  };

  const runDdlInSandbox = async () => {
    if (!ddl) return;
    try {
      await onExecuteDdl(ddl);
      message.success('DDL 已在沙箱执行');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '执行失败');
    }
  };

  return (
    <Space direction="vertical" style={{ width: '100%' }} size={10}>
      <Card size="small">
        <Space wrap size={8}>
          <Button size="small" type="primary" disabled={!operable || locked} onClick={addTable}>添加表</Button>
          <Tooltip title="撤销（最近 50 步）"><Button size="small" disabled={!operable || locked || historyRef.current.past.length === 0} onClick={undo}>撤销</Button></Tooltip>
          <Tooltip title="重做"><Button size="small" disabled={!operable || locked || historyRef.current.future.length === 0} onClick={redo}>重做</Button></Tooltip>
          <Button size="small" loading={saving} disabled={!operable || locked} onClick={() => void saveNow()}>保存</Button>
          <Select
            size="small"
            style={{ width: 130 }}
            value={ddlEngine}
            onChange={(v) => setDdlEngine(v)}
            options={[
              { value: 'mysql', label: 'MySQL 方言' },
              { value: 'postgresql', label: 'PostgreSQL 方言' },
            ]}
          />
          <Button size="small" loading={ddlBusy} disabled={model.tables.length === 0} onClick={() => void generateDdl()}>生成 DDL</Button>
          <Button size="small" disabled={!operable || locked || model.tables.length === 0} onClick={() => void exportSql()}>导出 SQL</Button>
          <Button size="small" disabled={model.tables.length === 0} onClick={() => void exportImage('png')}>导出 PNG</Button>
          <Button size="small" disabled={model.tables.length === 0} onClick={() => void exportImage('svg')}>导出 SVG</Button>
          <Button size="small" disabled={!operable} loading={false} onClick={() => void importFromSandbox()}>从沙箱反向导入</Button>
          <Tag color={locked ? 'default' : blockingError ? 'red' : dirty ? 'orange' : 'success'}>
            {locked
              ? '已锁定'
              : blockingError
                ? `需先修正：${blockingError}`
                : dirty
                  ? '未保存（5 秒自动保存）'
                  : lastSavedAt
                    ? `已保存 ${lastSavedAt}`
                    : '已保存'} · v{version}
          </Tag>
        </Space>
      </Card>

      <div style={{ display: 'flex', gap: 12, alignItems: 'stretch', minHeight: 460 }}>
        <div
          ref={wrapperRef}
          style={{ flex: 1, minWidth: 0, height: 460, border: '1px solid rgba(255,255,255,0.12)', borderRadius: 8, overflow: 'hidden' }}
        >
          {loading ? (
            <div style={{ display: 'grid', placeItems: 'center', height: '100%' }}>
              <Typography.Text type="secondary">加载中…</Typography.Text>
            </div>
          ) : (
            <ReactFlow<TableNodeType, Edge>
              nodes={nodes}
              edges={edges}
              nodeTypes={nodeTypes}
              onNodesChange={onNodesChange}
              onEdgesChange={onEdgesChange}
              onConnect={onConnect}
              onNodeClick={(_e, node) => setSelected(node.id)}
              onPaneClick={() => setSelected(null)}
              onNodeDragStop={onNodeDragStop}
              fitView
              deleteKeyCode={null}
              nodesDraggable={operable && !locked}
              nodesConnectable={operable && !locked}
              proOptions={{ hideAttribution: true }}
            >
              <Background gap={20} color="rgba(255,255,255,0.08)" />
              <Controls />
              <MiniMap pannable zoomable nodeColor="#123B45" maskColor="rgba(0,0,0,0.4)" />
            </ReactFlow>
          )}
        </div>

        <div style={{ width: 340, flexShrink: 0, maxHeight: 460, overflow: 'auto' }}>
          {selectedTable ? (
            <Card
              size="small"
              title={`表：${selectedTable.name || '(未命名)'}`}
              extra={<Button size="small" danger disabled={!operable || locked} onClick={() => deleteTable(selectedTable.name)}>删除表</Button>}
            >
              <Space direction="vertical" size={8} style={{ width: '100%' }}>
                <Input
                  size="small"
                  addonBefore="表名"
                  value={selectedTable.name}
                  disabled={!operable || locked}
                  onChange={(e) => {
                    const to = e.target.value;
                    mutateSelected((t) => ({ ...t, name: to }), { from: selectedTable.name, to });
                  }}
                />
                <Input
                  size="small"
                  addonBefore="注释"
                  value={selectedTable.comment ?? ''}
                  disabled={!operable || locked}
                  onChange={(e) => mutateSelected((t) => ({ ...t, comment: e.target.value || undefined }))}
                />
                <Divider style={{ margin: '8px 0' }} titlePlacement="start" plain>列</Divider>
                {(selectedTable.columns ?? []).map((col, ci) => (
                  <Card key={ci} size="small" styles={{ body: { padding: 8 } }}>
                    <Space direction="vertical" size={4} style={{ width: '100%' }}>
                      <Space.Compact style={{ width: '100%' }}>
                        <Input
                          size="small"
                          placeholder="列名"
                          value={col.name}
                          disabled={!operable || locked}
                          onChange={(e) => mutateSelected((t) => {
                            t.columns[ci] = { ...t.columns[ci], name: e.target.value };
                            return t;
                          })}
                        />
                        <Button size="small" danger disabled={!operable || locked} onClick={() => mutateSelected((t) => {
                          t.columns.splice(ci, 1);
                          return t;
                        })}>删</Button>
                      </Space.Compact>
                      <AutoComplete
                        size="small"
                        style={{ width: '100%' }}
                        value={col.type}
                        options={TYPE_OPTIONS}
                        disabled={!operable || locked}
                        onChange={(value) => mutateSelected((t) => {
                          t.columns[ci] = { ...t.columns[ci], type: value };
                          return t;
                        })}
                      />
                      <Space wrap size={4}>
                        <Checkbox
                          checked={Boolean(col.primaryKey)}
                          disabled={!operable || locked}
                          onChange={(e) => mutateSelected((t) => {
                            t.columns[ci] = { ...t.columns[ci], primaryKey: e.target.checked, nullable: e.target.checked ? false : t.columns[ci].nullable };
                            return t;
                          })}
                        >主键</Checkbox>
                        <Checkbox
                          checked={Boolean(col.nullable)}
                          disabled={!operable || locked}
                          onChange={(e) => mutateSelected((t) => {
                            t.columns[ci] = { ...t.columns[ci], nullable: e.target.checked };
                            return t;
                          })}
                        >可空</Checkbox>
                        <Checkbox
                          checked={Boolean(col.unique)}
                          disabled={!operable || locked}
                          onChange={(e) => mutateSelected((t) => {
                            t.columns[ci] = { ...t.columns[ci], unique: e.target.checked };
                            return t;
                          })}
                        >唯一</Checkbox>
                        <Checkbox
                          checked={Boolean(col.autoIncrement)}
                          disabled={!operable || locked}
                          onChange={(e) => mutateSelected((t) => {
                            t.columns[ci] = { ...t.columns[ci], autoIncrement: e.target.checked };
                            return t;
                          })}
                        >自增</Checkbox>
                      </Space>
                      <Input
                        size="small"
                        placeholder="默认值（可空）"
                        value={col.default === undefined || col.default === null ? '' : String(col.default)}
                        disabled={!operable || locked}
                        onChange={(e) => mutateSelected((t) => {
                          t.columns[ci] = { ...t.columns[ci], default: e.target.value === '' ? undefined : e.target.value };
                          return t;
                        })}
                      />
                    </Space>
                  </Card>
                ))}
                <Button
                  size="small"
                  block
                  disabled={!operable || locked}
                  onClick={() => mutateSelected((t) => {
                    t.columns.push({ name: `col_${t.columns.length + 1}`, type: 'varchar(50)', nullable: true });
                    return t;
                  })}
                >添加列</Button>

                <Divider style={{ margin: '8px 0' }} titlePlacement="start" plain>外键</Divider>
                {(selectedTable.foreignKeys ?? []).map((fk, fi) => (
                  <Card key={fi} size="small" styles={{ body: { padding: 8 } }}>
                    <Space direction="vertical" size={4} style={{ width: '100%' }}>
                      <Space.Compact style={{ width: '100%' }}>
                        <Select
                          size="small"
                          style={{ width: '50%' }}
                          value={fk.columns[0]}
                          disabled={!operable || locked}
                          options={selectedTable.columns.map((c) => ({ value: c.name, label: `本表.${c.name}` }))}
                          onChange={(v) => mutateSelected((t) => {
                            t.foreignKeys![fi] = { ...t.foreignKeys![fi], columns: [v] };
                            return t;
                          })}
                        />
                        <Select
                          size="small"
                          style={{ width: '50%' }}
                          value={fk.referencedTable}
                          disabled={!operable || locked}
                          options={model.tables.filter((t) => t.name !== selectedTable.name).map((t) => ({ value: t.name, label: `→ ${t.name}` }))}
                          onChange={(v) => {
                            const refT = model.tables.find((t) => t.name === v);
                            const refCol = refT?.columns.find((c) => c.primaryKey)?.name ?? refT?.columns[0]?.name ?? '';
                            mutateSelected((t) => {
                              t.foreignKeys![fi] = { ...t.foreignKeys![fi], referencedTable: v, referencedColumns: [refCol] };
                              return t;
                            });
                          }}
                        />
                      </Space.Compact>
                      <Space.Compact style={{ width: '100%' }}>
                        <Select
                          size="small"
                          style={{ width: '60%' }}
                          value={fk.referencedColumns[0]}
                          disabled={!operable || locked}
                          options={(model.tables.find((t) => t.name === fk.referencedTable)?.columns ?? []).map((c) => ({ value: c.name, label: `被引用.${c.name}` }))}
                          onChange={(v) => mutateSelected((t) => {
                            t.foreignKeys![fi] = { ...t.foreignKeys![fi], referencedColumns: [v] };
                            return t;
                          })}
                        />
                        <Select
                          size="small"
                          style={{ width: '30%' }}
                          value={fk.onDelete ?? 'NO ACTION'}
                          disabled={!operable || locked}
                          options={['NO ACTION', 'CASCADE', 'SET NULL', 'RESTRICT'].map((a) => ({ value: a, label: a }))}
                          onChange={(v) => mutateSelected((t) => {
                            t.foreignKeys![fi] = { ...t.foreignKeys![fi], onDelete: v };
                            return t;
                          })}
                        />
                        <Button size="small" danger disabled={!operable || locked} onClick={() => mutateSelected((t) => {
                          t.foreignKeys!.splice(fi, 1);
                          return t;
                        })}>删</Button>
                      </Space.Compact>
                    </Space>
                  </Card>
                ))}
                <Button
                  size="small"
                  block
                  disabled={!operable || locked || selectedTable.columns.length === 0 || model.tables.length < 2}
                  onClick={() => mutateSelected((t) => {
                    const other = model.tables.find((x) => x.name !== t.name);
                    const srcCol = t.columns.find((c) => c.primaryKey)?.name ?? t.columns[0]?.name ?? '';
                    const refCol = other?.columns.find((c) => c.primaryKey)?.name ?? other?.columns[0]?.name ?? '';
                    t.foreignKeys = t.foreignKeys ?? [];
                    t.foreignKeys.push({
                      name: `fk_${t.name}_${srcCol}`,
                      columns: [srcCol],
                      referencedTable: other?.name ?? '',
                      referencedColumns: [refCol],
                      onDelete: 'NO ACTION',
                    });
                    return t;
                  })}
                >添加外键</Button>
              </Space>
            </Card>
          ) : (
            <Card size="small" title="属性面板">
              <Typography.Text type="secondary">
                {model.tables.length === 0
                  ? '画布为空：点击“添加表”创建实体，或“从沙箱反向导入”读取当前数据库结构。拖动节点右侧圆点连接到另一张表可创建外键。'
                  : '点击画布中的表以编辑列、主键、唯一约束与外键；拖动节点可布局，5 秒后自动保存。'}
              </Typography.Text>
            </Card>
          )}

          {issues.length > 0 && (
            <Alert
              style={{ marginTop: 8 }}
              type="warning"
              showIcon
              message={`模型校验提示（${issues.length} 条，不阻止保存）`}
              description={
                <ul style={{ margin: 0, paddingLeft: 16, maxHeight: 180, overflow: 'auto' }}>
                  {issues.slice(0, 20).map((i, idx) => (
                    <li key={idx}>
                      <a
                        onClick={() => {
                          if (i.table && model.tables.some((t) => t.name === i.table)) setSelected(i.table);
                        }}
                      >
                        {i.message}
                      </a>
                    </li>
                  ))}
                </ul>
              }
            />
          )}
        </div>
      </div>

      <Modal
        open={ddlOpen}
        title={`生成的 DDL（${ddlEngine === 'mysql' ? 'MySQL' : 'PostgreSQL'}）`}
        width={760}
        onCancel={() => setDdlOpen(false)}
        footer={
          <Space>
            <Button
              onClick={() => {
                if (ddl) void navigator.clipboard?.writeText(ddl).then(() => message.success('已复制')).catch(() => message.warning('复制失败，请手动选择'));
              }}
            >复制</Button>
            <Button type="primary" disabled={!operable} onClick={() => void runDdlInSandbox()}>在沙箱执行</Button>
            <Button onClick={() => setDdlOpen(false)}>关闭</Button>
          </Space>
        }
      >
        <Input.TextArea
          readOnly
          rows={16}
          value={ddl ?? ''}
          style={{ fontFamily: 'ui-monospace, SFMono-Regular, Menlo, monospace', fontSize: 12 }}
        />
      </Modal>

      <Modal
        open={pendingImport !== null}
        title="反向导入：替换还是合并？"
        onCancel={() => setPendingImport(null)}
        footer={
          <Space>
            <Button onClick={() => setPendingImport(null)}>取消</Button>
            <Button onClick={() => applyImport(true)}>合并（仅补充新表）</Button>
            <Button type="primary" onClick={() => applyImport(false)}>替换画布</Button>
          </Space>
        }
      >
        <Typography.Text>
          从沙箱读取到 {pendingImport?.tables.length ?? 0} 张表。替换会用沙箱结构覆盖当前画布；合并只把画布中不存在的表加进来。
        </Typography.Text>
      </Modal>
    </Space>
  );
}

export default function ErCanvas(props: {
  attemptId: number;
  operable: boolean;
  role: string;
  dbEngine: string;
  onExecuteDdl: (ddl: string) => Promise<void>;
}) {
  return (
    <ReactFlowProvider>
      <ErCanvasInner {...props} />
    </ReactFlowProvider>
  );
}
