import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import {
  Alert, App, Button, Card, Descriptions, List, Select, Space, Spin, Table, Tabs, Tag, Typography,
} from 'antd';
import { BulbOutlined } from '@ant-design/icons';
import {
  api, auth, engineText, postJson, statusText, type AttemptInfo, type HintLevel, type HintResponse, type ProgressInfo, type SqlExecResponse,
} from '../api';
import { useAuth } from '../App';
import CompletionRing from '../components/CompletionRing';
import SqlEditor from '../components/SqlEditor';
import TerminalPane from '../components/TerminalPane';
import ErCanvas from '../components/ErCanvas';
import TopologyDiagram from '../components/TopologyDiagram';

const ACTIVE = ['queued', 'provisioning', 'ready', 'active'];
const OPERABLE = ['ready', 'active'];

type FileEntry = { path: string; sizeBytes: number; modifiedAt: string };

/** 操作反馈（F-04-02 的轻量实现）：根据 SQL 文本给出语句类型与目标对象提示。 */
function describeSql(sqlText: string): { kind: string; target: string; note: string } {
  const text = sqlText.replace(/--.*$/gm, '').replace(/\/\*[\s\S]*?\*\//g, '').trim();
  const first = text.split(/\s+/)[0]?.toUpperCase() ?? '';
  const tableMatch = text.match(/\b(?:FROM|INTO|UPDATE|TABLE|JOIN)\s+[`"']?([A-Za-z0-9_.]+)/i);
  const target = tableMatch?.[1] ?? '—';
  if (['SELECT', 'SHOW', 'DESCRIBE', 'DESC', 'EXPLAIN', 'WITH'].includes(first)) {
    return { kind: '读取查询', target, note: '只读语句，不修改数据；执行后自动触发完成度判定' };
  }
  if (['INSERT', 'UPDATE', 'DELETE', 'REPLACE'].includes(first)) {
    return { kind: '数据写入', target, note: '写入语句会改变数据，请确认 WHERE 条件；大事务可回滚' };
  }
  if (['CREATE', 'ALTER', 'DROP', 'TRUNCATE', 'RENAME'].includes(first)) {
    return { kind: '结构变更 DDL', target, note: 'DDL 在 MySQL 中会隐式提交当前事务' };
  }
  if (['GRANT', 'REVOKE', 'CREATE USER', 'DROP USER'].includes(first) || /\b(GRANT|REVOKE)\b/i.test(first)) {
    return { kind: '权限变更', target, note: '权限变更后需用目标账号验证最小权限' };
  }
  if (['KILL', 'SET', 'USE', 'START', 'STOP', 'RESET', 'CHANGE'].includes(first)) {
    return { kind: '运维/会话控制', target, note: '影响当前会话、复制或容器服务状态' };
  }
  return { kind: '其他语句', target, note: '执行结果与耗时见下方' };
}

function toCsv(columns: { name: string }[], rows: unknown[][]): string {
  const esc = (v: unknown) => {
    if (v === null || v === undefined) return '';
    const s = String(v);
    return /[",\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  };
  const lines = [columns.map((c) => esc(c.name)).join(',')];
  for (const row of rows) lines.push(row.map(esc).join(','));
  return `\ufeff${lines.join('\r\n')}`;
}

export default function WorkspacePage() {
  const { id } = useParams<{ id: string }>();
  const attemptId = Number(id);
  const navigate = useNavigate();
  const { message, modal } = App.useApp();
  const { features } = useAuth();

  const [attempt, setAttempt] = useState<AttemptInfo | null>(null);
  const [progress, setProgress] = useState<ProgressInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const [activeTab, setActiveTab] = useState('brief');
  // 当前操作的数据库角色：multi 拓扑（master/replica、source/target、primary/standby）必须按角色选择
  const [dbRole, setDbRole] = useState('primary');

  // SQL 工作台
  const [sql, setSql] = useState('SELECT 1;');
  const [sqlResult, setSqlResult] = useState<SqlExecResponse | null>(null);
  const [sqlRunning, setSqlRunning] = useState(false);
  const [sqlHistory, setSqlHistory] = useState<string[]>(() => {
    try {
      return JSON.parse(sessionStorage.getItem(`dtp-sql-hist-${attemptId}`) ?? '[]') as string[];
    } catch {
      return [];
    }
  });

  // 完成度变化 / 倒计时 / 检查状态
  const prevCheckpointRef = useRef<Record<string, string>>({});
  const [dropNotice, setDropNotice] = useState<string | null>(null);
  const [checking, setChecking] = useState(false);
  const [nowMs, setNowMs] = useState(() => Date.now());

  // 工作区文件
  const [files, setFiles] = useState<FileEntry[]>([]);

  // 分步引导：已查看的各级提示文本 / 折叠状态
  const [hints, setHints] = useState<Record<string, Partial<Record<HintLevel, string>>>>({});
  const [guideCollapsed, setGuideCollapsed] = useState(() => {
    try {
      return localStorage.getItem(`dtp-guide-collapsed-${attemptId}`) === '1';
    } catch {
      return false;
    }
  });
  const toggleGuideCollapsed = () => {
    setGuideCollapsed((prev) => {
      const next = !prev;
      try {
        localStorage.setItem(`dtp-guide-collapsed-${attemptId}`, next ? '1' : '0');
      } catch {
        // ignore
      }
      return next;
    });
  };

  const controlContainer = async (role: string, action: 'start' | 'stop') => {
    try {
      await postJson(`/api/v1/attempts/${attemptId}/containers/${role}/${action}`, {});
      message.success(action === 'start' ? '已启动容器' : '已停止容器');
      await refresh();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '操作失败');
    }
  };

  const refresh = useCallback(async () => {
    if (!Number.isFinite(attemptId)) return;
    try {
      const [a, p] = await Promise.all([
        api<AttemptInfo>(`/api/v1/attempts/${attemptId}`),
        api<ProgressInfo>(`/api/v1/attempts/${attemptId}/progress`),
      ]);
      setAttempt(a);
      setProgress(p);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '加载失败');
    } finally {
      setLoading(false);
    }
  }, [attemptId, message]);

  useEffect(() => {
    refresh();
    const timer = setInterval(refresh, 2000);
    return () => clearInterval(timer);
  }, [refresh]);

  // 拓扑就绪后把默认角色对齐到实际容器角色（主从/迁移实验没有 primary）
  useEffect(() => {
    if (attempt && attempt.containers.length > 0 && !attempt.containers.some((c) => c.role === dbRole)) {
      setDbRole(attempt.containers[0].role);
    }
  }, [attempt, dbRole]);

  // SignalR 实时事件（同时保留 2 秒轮询兜底）
  useEffect(() => {
    if (!Number.isFinite(attemptId)) return;
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/attempts', { accessTokenFactory: () => auth.accessToken ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    const handler = () => {
      refresh();
    };
    for (const evt of ['AttemptReady', 'AttemptFailed', 'AttemptExpired', 'AttemptCompleted', 'CompletionUpdated', 'QueuePositionChanged', 'TopologyChanged']) {
      connection.on(evt, handler);
    }
    connection.start().catch(() => undefined);
    return () => {
      connection.stop().catch(() => undefined);
    };
  }, [attemptId, refresh]);

  const handleTermError = useCallback((msg: string) => message.error(msg), [message]);

  const loadFiles = useCallback(async () => {
    try {
      setFiles(await api<FileEntry[]>(`/api/v1/attempts/${attemptId}/files`));
    } catch (e) {
      message.error(e instanceof Error ? e.message : '文件列表加载失败');
    }
  }, [attemptId, message]);

  useEffect(() => {
    if (activeTab === 'files') loadFiles();
  }, [activeTab, loadFiles]);

  // 倒计时每秒刷新
  useEffect(() => {
    const timer = setInterval(() => setNowMs(Date.now()), 1000);
    return () => clearInterval(timer);
  }, []);

  // 完成度下降检测：记录上次检查点状态，已达成的检查点变为未达成时提示
  useEffect(() => {
    if (!progress) return;
    const prev = prevCheckpointRef.current;
    const next: Record<string, string> = {};
    const drops: string[] = [];
    for (const cp of progress.checkpoints) {
      next[cp.id] = cp.status;
      if (prev[cp.id] === 'met' && cp.status === 'unmet') drops.push(cp.title);
    }
    prevCheckpointRef.current = next;
    if (drops.length > 0) {
      setDropNotice(`完成度下降：检查点「${drops[0]}」由已达成变为未达成${drops.length > 1 ? ` 等 ${drops.length} 项` : ''}`);
      const timer = window.setTimeout(() => setDropNotice(null), 6000);
      return () => window.clearTimeout(timer);
    }
  }, [progress]);

  if (loading) {
    return (
      <div style={{ display: 'grid', placeItems: 'center', minHeight: 320 }}>
        <Spin />
      </div>
    );
  }
  if (!attempt) {
    return <Typography.Paragraph type="secondary">实验尝试不存在。</Typography.Paragraph>;
  }

  const status = attempt.status;
  const operable = OPERABLE.includes(status);
  const canEnd = status === 'queued' || operable;
  const roleOptions = (attempt.containers.length > 0 ? attempt.containers.map((c) => c.role) : ['primary']).map((r) => ({ label: `角色：${r}`, value: r }));
  const completionValue = Number(progress?.completion ?? attempt.completion);
  const remainMs = new Date(attempt.deadlineAt).getTime() - nowMs;
  const remainMin = Math.floor(Math.max(0, remainMs) / 60000);
  const remainSec = Math.floor((Math.max(0, remainMs) % 60000) / 1000);
  const countdownText = remainMs <= 0 ? '已超时' : `${String(remainMin).padStart(2, '0')}:${String(remainSec).padStart(2, '0')}`;
  const deadlineSoon = remainMs > 0 && remainMs <= 10 * 60 * 1000;

  const manualCheck = async () => {
    setChecking(true);
    try {
      const resp = await postJson<{ finished: boolean; progress: ProgressInfo }>(`/api/v1/attempts/${attemptId}/check`, {});
      setProgress(resp.progress);
      message[resp.finished ? 'success' : 'info'](resp.finished ? '检查完成' : '判定仍在进行，稍后自动刷新');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '检查失败');
    } finally {
      setChecking(false);
    }
  };

  const levelLabel: Record<HintLevel, string> = { direction: '方向提示', method: '方法提示', answer: '参考答案' };

  const fetchHint = async (checkpointId: string, level: HintLevel) => {
    try {
      const resp = await postJson<HintResponse>(`/api/v1/attempts/${attemptId}/hints/${checkpointId}?level=${level}`, {});
      setHints((prev) => ({ ...prev, [checkpointId]: { ...prev[checkpointId], [level]: resp.hint } }));
      if (resp.penaltyApplied) {
        message.warning(`已查看${levelLabel[level]}，该检查点完成度按 ${resp.hintPenalty} 折减`);
      }
      await refresh();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '获取提示失败');
    }
  };

  const useHint = (checkpointId: string, title: string, level: HintLevel = 'method', hintUsed = false) => {
    if (level === 'direction' || hintUsed) {
      void fetchHint(checkpointId, level);
      return;
    }
    modal.confirm({
      title: `查看${levelLabel[level]}：${title}`,
      content: `查看${levelLabel[level]}后该检查点的完成度贡献将按 0.5 系数折减，且不可撤销。确认查看？`,
      okText: '确认查看',
      cancelText: '取消',
      onOk: () => fetchHint(checkpointId, level),
    });
  };

  const endAttempt = () => {
    modal.confirm({
      title: '结束本次实验？',
      content: '结束后沙箱将被销毁，当前完成度与检查点结果保留，不可继续操作。',
      okText: '结束实验',
      cancelText: '取消',
      okButtonProps: { danger: true },
      onOk: async () => {
        try {
          await postJson(`/api/v1/attempts/${attemptId}/end`, {});
          message.success('已结束实验');
          navigate(`/workspace/${attemptId}/record`);
        } catch (e) {
          message.error(e instanceof Error ? e.message : '结束失败');
        }
      },
    });
  };

  const runSql = async () => {
    if (!sql.trim()) return;
    setSqlRunning(true);
    const executed = sql;
    try {
      setSqlResult(await api<SqlExecResponse>(`/api/v1/attempts/${attemptId}/sql`, { method: 'POST', body: JSON.stringify({ role: dbRole, sql: executed }) }));
      setSqlHistory((prev) => {
        const next = [executed, ...prev.filter((x) => x !== executed)].slice(0, 20);
        try {
          sessionStorage.setItem(`dtp-sql-hist-${attemptId}`, JSON.stringify(next));
        } catch {
          // ignore
        }
        return next;
      });
      refresh();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '执行失败');
    } finally {
      setSqlRunning(false);
    }
  };

  const exportCsv = () => {
    if (!sqlResult?.columns?.length) return;
    const csv = toCsv(sqlResult.columns, sqlResult.rows ?? []);
    const blob = new Blob([csv], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `attempt-${attemptId}-result.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  const downloadFile = async (path: string) => {
    try {
      const resp = await fetch(`/api/v1/attempts/${attemptId}/files/${path.split('/').map(encodeURIComponent).join('/')}`, {
        headers: auth.accessToken ? { Authorization: `Bearer ${auth.accessToken}` } : undefined,
      });
      if (!resp.ok) throw new Error(`下载失败（HTTP ${resp.status}）`);
      const blob = await resp.blob();
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = path.split('/').pop() ?? 'file';
      a.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '下载失败');
    }
  };


  const statusTag = (
    <Tag color={status === 'completed' ? 'success' : operable ? 'processing' : status === 'queued' || status === 'provisioning' ? 'blue' : 'default'}>
      {statusText[status] ?? status}
    </Tag>
  );

  return (
    <div style={{ display: 'grid', gap: 16 }}>
      <section className="surface ws-header">
        <div className="ws-top">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
            <h1 className="ws-title">{attempt.task?.title ?? `尝试 #${attempt.id}`}</h1>
            {statusTag}
            {attempt.task?.scenario && <Tag style={{ marginInlineEnd: 0 }}>{attempt.task.scenario.name}</Tag>}
            {status === 'queued' && attempt.queuePosition && <Tag color="blue">排队第 {attempt.queuePosition} 位</Tag>}
            {attempt.endReason && <Tag>{attempt.endReason}</Tag>}
          </div>
          <Space>
            <Button onClick={refresh}>刷新</Button>
            {canEnd && (
              <Button danger onClick={endAttempt}>
                结束实验
              </Button>
            )}
          </Space>
        </div>
        <div className="ws-stats">
          <CompletionRing percent={completionValue} completed={status === 'completed'} dropped={Boolean(dropNotice)} />
          <div className="ws-stat">
            <div className="k">剩余时间</div>
            <div className={`ws-timer${deadlineSoon ? ' soon' : ''}`}>{countdownText}</div>
            {deadlineSoon && <div style={{ fontSize: 11.5, color: 'var(--warning)' }}>不足 10 分钟</div>}
          </div>
          <div className="ws-stat">
            <div className="k">数据库引擎</div>
            <div className="v">{engineText(attempt.task?.dbEngine ?? '')}</div>
          </div>
          <div className="ws-stat">
            <div className="k">拓扑</div>
            <div className="v">{attempt.task?.topology}</div>
          </div>
          <div className="ws-stat">
            <div className="k">截止时间</div>
            <div className="v">{new Date(attempt.deadlineAt).toLocaleString()}</div>
          </div>
          <div className="ws-stat">
            <div className="k">沙箱容器</div>
            <div className="v">
              {attempt.containers.length === 0 ? '—' : attempt.containers.map((c) => `${c.role}:${c.state}`).join('，')}
            </div>
          </div>
        </div>
        {dropNotice && <Alert style={{ marginTop: 12 }} type="warning" showIcon message={dropNotice} />}
      </section>

      <section className="surface" style={{ padding: '4px 20px 20px' }}>
        <Tabs
          activeKey={activeTab}
          onChange={setActiveTab}
          items={[
            {
              key: 'brief',
              label: '任务说明',
              children: (
                <Space direction="vertical" style={{ width: '100%' }} size={12}>
                  {!operable && status !== 'completed' && (
                    <Alert type="info" showIcon message={status === 'queued' || status === 'provisioning' ? '环境准备中，就绪后即可操作' : '实验已结束，以下为冻结结果'} />
                  )}
                  <Space>
                    <Button type="primary" loading={checking} disabled={!operable} onClick={manualCheck}>
                      立即检查
                    </Button>
                    {checking && <Typography.Text type="secondary">正在检查…</Typography.Text>}
                    {progress?.lastEvaluation && (
                      <Typography.Text type="secondary">
                        最近判定：{new Date(progress.lastEvaluation.finishedAt).toLocaleTimeString()}（{progress.lastEvaluation.trigger}
                        {progress.lastEvaluation.partial ? '，部分完成' : ''}）
                      </Typography.Text>
                    )}
                  </Space>
                  {progress?.lastEvaluation?.error && <Alert type="warning" showIcon message={progress.lastEvaluation.error} />}
                  {features.studyGuideEnabled && progress?.guide?.enabled && (
                    <div className="guide-panel">
                      <div className="guide-head">
                        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                          <BulbOutlined style={{ color: 'var(--primary)' }} />
                          <span style={{ fontWeight: 600 }}>分步引导</span>
                          <span className="section-count">{progress.checkpoints.length} 个步骤</span>
                        </div>
                        <Button size="small" type="text" onClick={toggleGuideCollapsed}>
                          {guideCollapsed ? '展开引导' : '收起引导'}
                        </Button>
                      </div>
                      {!guideCollapsed && (
                        <>
                          {progress.guide.background && <p className="guide-background">{progress.guide.background}</p>}
                          {(progress.guide.prerequisites.length > 0 || progress.guide.goals.length > 0) && (
                            <div className="guide-meta-grid">
                              {progress.guide.prerequisites.length > 0 && (
                                <div>
                                  <div className="guide-meta-label">前置知识点</div>
                                  <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                                    {progress.guide.prerequisites.map((p) => (
                                      <span className="pill" key={p}>
                                        {p}
                                      </span>
                                    ))}
                                  </div>
                                </div>
                              )}
                              {progress.guide.goals.length > 0 && (
                                <div>
                                  <div className="guide-meta-label">学习目标</div>
                                  <ul className="guide-goals">
                                    {progress.guide.goals.map((g) => (
                                      <li key={g}>{g}</li>
                                    ))}
                                  </ul>
                                </div>
                              )}
                            </div>
                          )}
                          <div className="guide-steps">
                            {progress.checkpoints.map((cp, idx) => {
                              const isDone = cp.status === 'met';
                              const isCurrent = !isDone && progress.checkpoints.slice(0, idx).every((c) => c.status === 'met');
                              const levels = cp.hintLevels ?? { direction: false, method: false, answer: false };
                              const shown = hints[cp.id] ?? {};
                              const g = cp.guide;
                              return (
                                <div key={cp.id} className={`guide-step${isDone ? ' done' : ''}${isCurrent ? ' current' : ''}`}>
                                  <div className="guide-step-head">
                                    <span className="checkpoint-idx">{String(idx + 1).padStart(2, '0')}</span>
                                    <span className="guide-step-title">{cp.title}</span>
                                    <span className={`pill${isDone ? ' success' : isCurrent ? ' primary' : ''}`}>
                                      {isDone ? '已完成' : isCurrent ? '当前步骤' : '未开始'}
                                    </span>
                                  </div>
                                  {g && (
                                    <div className="guide-step-body">
                                      {g.goal && (
                                        <div>
                                          <span className="guide-k">目标</span>
                                          {g.goal}
                                        </div>
                                      )}
                                      {g.how && (
                                        <div>
                                          <span className="guide-k">怎么做</span>
                                          {g.how}
                                        </div>
                                      )}
                                      {g.points.length > 0 && (
                                        <div>
                                          <span className="guide-k">要点</span>
                                          <ul className="guide-goals">
                                            {g.points.map((p) => (
                                              <li key={p}>{p}</li>
                                            ))}
                                          </ul>
                                        </div>
                                      )}
                                    </div>
                                  )}
                                  {cp.hasHint && (
                                    <div className="guide-hints">
                                      {(['direction', 'method', 'answer'] as HintLevel[]).map((level) => {
                                        if (!levels[level]) return null;
                                        const text =
                                          shown[level] ?? (level === 'method' && cp.hintUsed && cp.hint ? cp.hint : undefined);
                                        const label =
                                          level === 'direction'
                                            ? '方向提示（免费）'
                                            : level === 'method'
                                              ? '方法提示（折减）'
                                              : '参考答案（折减）';
                                        return (
                                          <div key={level} className="guide-hint-row">
                                            {text ? (
                                              <div className="guide-hint-text">
                                                <span className="guide-k">
                                                  {level === 'direction' ? '方向' : level === 'method' ? '方法' : '答案'}
                                                </span>
                                                {text}
                                              </div>
                                            ) : (
                                              <Button
                                                size="small"
                                                disabled={!operable}
                                                onClick={() => useHint(cp.id, cp.title, level, cp.hintUsed)}
                                              >
                                                {cp.hintUsed && level !== 'direction' ? label.replace('（折减）', '') : label}
                                              </Button>
                                            )}
                                          </div>
                                        );
                                      })}
                                    </div>
                                  )}
                                </div>
                              );
                            })}
                          </div>
                        </>
                      )}
                    </div>
                  )}
                  <List
                    dataSource={progress?.checkpoints ?? []}
                    renderItem={(cp) => (
                      <List.Item
                        actions={[
                          features.studyGuideEnabled && progress?.guide?.enabled ? null : cp.hintUsed ? (
                            <Typography.Text key="hint" type="secondary" style={{ maxWidth: 420 }}>
                              提示：{cp.hint}
                            </Typography.Text>
                          ) : cp.hasHint ? (
                            <Button key="hint" size="small" disabled={!operable} onClick={() => useHint(cp.id, cp.title)}>
                              查看提示（完成度折减）
                            </Button>
                          ) : null,
                        ].filter(Boolean)}
                      >
                        <List.Item.Meta
                          title={
                            <Space>
                              <Typography.Text>{cp.title}</Typography.Text>
                              <Tag color={cp.status === 'met' ? 'success' : cp.status === 'error' ? 'warning' : 'default'}>
                                {cp.status === 'met' ? '已达成' : cp.status === 'error' ? '判定异常' : '未达成'}
                              </Tag>
                              {cp.hintUsed && <Tag color="orange">已看提示</Tag>}
                            </Space>
                          }
                          description={`权重 ${cp.weight} · 贡献 ${cp.contribution} 分`}
                        />
                      </List.Item>
                    )}
                  />
                </Space>
              ),
            },
            {
              key: 'sql',
              label: 'SQL 工作台',
              children: (
                <Space direction="vertical" style={{ width: '100%' }} size={10}>
                  <SqlEditor value={sql} onChange={setSql} onExecute={runSql} readOnly={!operable} height={220} />
                  <Space wrap>
                    <Select
                      size="small"
                      style={{ width: 140 }}
                      value={dbRole}
                      onChange={(v) => setDbRole(v)}
                      options={roleOptions}
                    />
                    <Button type="primary" loading={sqlRunning} disabled={!operable} onClick={runSql}>
                      执行（Ctrl+Enter）
                    </Button>
                    {sqlResult?.ok && sqlResult.columns.length > 0 && (
                      <Button disabled={!operable} onClick={exportCsv}>
                        导出 CSV
                      </Button>
                    )}
                    <Typography.Text type="secondary">执行结果自动触发判定</Typography.Text>
                  </Space>
                  {sqlHistory.length > 0 && (
                    <Card size="small" title="本次尝试 SQL 历史（点击回填）">
                      <Space direction="vertical" size={4} style={{ width: '100%', maxHeight: 140, overflow: 'auto' }}>
                        {sqlHistory.map((h, idx) => (
                          <Typography.Link
                            key={idx}
                            onClick={() => setSql(h)}
                            style={{ whiteSpace: 'pre-wrap', fontFamily: 'ui-monospace, SFMono-Regular, Menlo, monospace', fontSize: 12 }}
                          >
                            {h.length > 120 ? `${h.slice(0, 120)}…` : h}
                          </Typography.Link>
                        ))}
                      </Space>
                    </Card>
                  )}
                  {sqlResult?.ok && (
                    <Alert
                      type="info"
                      showIcon
                      message={`这条语句发生了什么：${describeSql(sql).kind} · 目标 ${describeSql(sql).target}`}
                      description={describeSql(sql).note}
                    />
                  )}
                  {sqlResult && (
                    <Card size="small">
                      {sqlResult.ok ? (
                        <>
                          <Space style={{ marginBottom: 8 }} wrap>
                            <Tag color="success">成功</Tag>
                            <Tag>耗时 {sqlResult.durationMs} ms</Tag>
                            {sqlResult.rowsAffected !== null && <Tag>影响 {sqlResult.rowsAffected} 行</Tag>}
                            <Tag>{sqlResult.rowCount} 行{sqlResult.truncated ? '（已截断至 500 行）' : ''}</Tag>
                          </Space>
                          {sqlResult.columns.length > 0 && (
                            <Table
                              size="small"
                              scroll={{ x: true }}
                              pagination={{ pageSize: 10, showSizeChanger: false }}
                              rowKey={(_, index) => String(index)}
                              dataSource={sqlResult.rows.map((row, i) => ({ __key: i, row }))}
                              columns={sqlResult.columns.map((col, idx) => ({
                                title: `${col.name} (${col.type})`,
                                render: (_: unknown, rec: { row: unknown[] }) => {
                                  const v = rec.row[idx];
                                  return v === null || v === undefined ? <Typography.Text type="secondary">NULL</Typography.Text> : String(v);
                                },
                              }))}
                            />
                          )}
                        </>
                      ) : (
                        <Alert
                          type="error"
                          showIcon
                          message={sqlResult.error?.message ?? '执行失败'}
                          description={sqlResult.error?.nativeCode ? `错误码 ${sqlResult.error.nativeCode}` : undefined}
                        />
                      )}
                    </Card>
                  )}
                </Space>
              ),
            },
            {
              key: 'terminal',
              label: '终端',
              children: (
                <Tabs
                  size="small"
                  activeKey={dbRole}
                  onChange={setDbRole}
                  destroyOnHidden
                  items={roleOptions.map((r) => ({
                    key: r.value,
                    label: r.label,
                    children: (
                      <TerminalPane
                        attemptId={attemptId}
                        role={r.value}
                        operable={operable}
                        onError={handleTermError}
                      />
                    ),
                  }))}
                />
              ),
            },
            {
              key: 'files',
              label: '工作区文件',
              children: (
                <Space direction="vertical" style={{ width: '100%' }}>
                  <Button size="small" onClick={loadFiles}>
                    刷新
                  </Button>
                  <List
                    size="small"
                    locale={{ emptyText: '工作区暂无文件' }}
                    dataSource={files}
                    renderItem={(f) => (
                      <List.Item actions={[<Button key="dl" size="small" onClick={() => downloadFile(f.path)}>下载</Button>]}>
                        <Space>
                          <Typography.Text code>{f.path}</Typography.Text>
                          <Typography.Text type="secondary">{f.sizeBytes} 字节</Typography.Text>
                        </Space>
                      </List.Item>
                    )}
                  />
                </Space>
              ),
            },
            {
              key: 'er',
              label: 'ER 建模',
              children: (
                <Space direction="vertical" style={{ width: '100%' }} size={10}>
                  <Space wrap>
                    <Select size="small" style={{ width: 140 }} value={dbRole} onChange={(v) => setDbRole(v)} options={roleOptions} />
                    <Typography.Text type="secondary">画布编辑、撤销重做（50 步）、5 秒自动保存、模型校验提示与 PNG/SVG 导出；反向导入与“在沙箱执行 DDL”使用上方角色</Typography.Text>
                  </Space>
                  <ErCanvas
                    attemptId={attemptId}
                    operable={operable}
                    role={dbRole}
                    dbEngine={attempt.task?.dbEngine ?? ''}
                    onExecuteDdl={async (ddlText) => {
                      const resp = await postJson<SqlExecResponse>(`/api/v1/attempts/${attemptId}/sql`, { role: dbRole, sql: ddlText });
                      if (!resp.ok) throw new Error(resp.error?.message ?? '执行 DDL 失败');
                      refresh();
                    }}
                  />
                </Space>
              ),
            },
            {
              key: 'topology',
              label: '拓扑视图',
              children: (
                <Space direction="vertical" style={{ width: '100%' }} size={10}>
                  <TopologyDiagram attemptId={attemptId} />
                  <Descriptions size="small" column={1} bordered>
                  <Descriptions.Item label="拓扑类型">{attempt.task?.topology}</Descriptions.Item>
                  <Descriptions.Item label="数据库引擎">{attempt.task?.dbEngine}</Descriptions.Item>
                  <Descriptions.Item label="容器角色">
                    {attempt.containers.length === 0
                      ? '尚未创建'
                      : attempt.containers.map((c) => `${c.role}（${c.state}）`).join('，')}
                  </Descriptions.Item>
                  <Descriptions.Item label="容器控制">
                    {attempt.task?.topology === 'mysql-replication' || attempt.task?.topology === 'pg-replication' || attempt.task?.topology === 'single' ? (
                      <Space wrap>
                        {attempt.containers.map((c) => (
                          <Space key={c.role}>
                            <Tag>{c.role}</Tag>
                            <Button size="small" disabled={!operable} onClick={() => controlContainer(c.role, 'start')}>启动</Button>
                            <Button size="small" danger disabled={!operable} onClick={() => controlContainer(c.role, 'stop')}>停止</Button>
                          </Space>
                        ))}
                        {(attempt.task?.topology === 'mysql-replication' || attempt.task?.topology === 'pg-replication') && (
                          <Button
                            size="small"
                            disabled={!operable}
                            onClick={async () => {
                              try {
                                await postJson(`/api/v1/attempts/${attemptId}/rebuild-replica`, {});
                                message.success('已提交重建从库任务');
                              } catch (e) {
                                message.error(e instanceof Error ? e.message : '提交失败');
                              }
                            }}
                          >
                            重建从库
                          </Button>
                        )}
                      </Space>
                    ) : (
                      '当前拓扑不提供容器控制'
                    )}
                  </Descriptions.Item>
                </Descriptions>
                </Space>
              ),
            },
          ]}
        />
      </section>

      {status === 'completed' && (
        <section className="surface">
          <div className="surface-body" style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, flexWrap: 'wrap' }}>
            <Space>
              <Tag color="success" style={{ marginInlineEnd: 0 }}>实验已完成 100%</Tag>
              <span className="muted" style={{ fontSize: 13 }}>完成度已达标，可查看完成记录或返回场景广场继续练习。</span>
            </Space>
            <Button onClick={() => navigate(`/workspace/${attemptId}/record`)}>查看完成记录</Button>
          </div>
        </section>
      )}
    </div>
  );
}
