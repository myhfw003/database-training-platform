import { useEffect, useMemo, useRef, useState } from 'react';
import {
  Alert,
  Button,
  Descriptions,
  Drawer,
  Modal,
  Space,
  Spin,
  Tabs,
  Typography,
  App,
} from 'antd';
import { ApiOutlined, ReloadOutlined } from '@ant-design/icons';
import { useNavigate, useParams } from 'react-router-dom';
import {
  computeProgress,
  DEMO_LAB_ID,
  findLab,
  initialFiles,
  MODULES,
  scenarioStepsFor,
  topologyMetrics,
  type ProgressItem,
  type SqlResult,
  type TerminalFile,
} from '../mocks/data';
import SqlWorkbench from '../components/SqlWorkbench';
import TerminalPane from '../components/TerminalPane';
import ErCanvas from '../components/ErCanvas';
import FilesPane from '../components/FilesPane';
import ScenarioFlow from '../components/diagrams/ScenarioFlow';
import TopologyDiagram from '../components/diagrams/TopologyDiagram';
import ScoreRing from '../components/diagrams/ScoreRing';

function fmt(sec: number): string {
  const m = Math.floor(sec / 60);
  const s = sec % 60;
  return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}

interface Flags {
  hasBackup: boolean;
  restored: boolean;
  indexChecked: boolean;
  opCount: number;
}

interface SessionState {
  flags: Flags;
  hintUsed: Record<string, boolean>;
}

const EMPTY_SESSION: SessionState = {
  flags: { hasBackup: false, restored: false, indexChecked: false, opCount: 0 },
  hintUsed: {},
};

const EMPTY_FLAGS: Flags = EMPTY_SESSION.flags;

function CountdownRing({ remaining, total }: { remaining: number; total: number }) {
  const size = 48;
  const stroke = 5;
  const r = (size - stroke) / 2;
  const c = 2 * Math.PI * r;
  const frac = Math.max(0, remaining / total);
  const warn = remaining <= 600;
  const color = warn ? '#fbbf24' : '#4c8dff';
  return (
    <div style={{ position: 'relative', width: size, height: size, flexShrink: 0 }} title="剩余时间">
      <svg width={size} height={size}>
        <circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke="#16253f" strokeWidth={stroke} />
        <circle
          cx={size / 2}
          cy={size / 2}
          r={r}
          fill="none"
          stroke={color}
          strokeWidth={stroke}
          strokeLinecap="round"
          strokeDasharray={c}
          strokeDashoffset={c * (1 - frac)}
          transform={`rotate(-90 ${size / 2} ${size / 2})`}
          style={{ transition: 'stroke-dashoffset 0.5s linear' }}
        />
      </svg>
      <div
        className="mono"
        style={{ position: 'absolute', inset: 0, display: 'grid', placeItems: 'center', fontSize: 10.5, fontWeight: 600, color: warn ? '#fcd34d' : '#c7d8f2' }}
      >
        {fmt(remaining)}
      </div>
    </div>
  );
}

export default function Attempt() {
  const { attemptId } = useParams();
  const navigate = useNavigate();
  const { modal: appModal, message } = App.useApp();
  const labId = sessionStorage.getItem('dtp_current_lab') || DEMO_LAB_ID;
  const lab = findLab(labId) ?? findLab(DEMO_LAB_ID)!;
  const isDemo = labId === DEMO_LAB_ID;

  const total = lab.minutes * 60;
  const [remaining, setRemaining] = useState(total);
  const [files, setFiles] = useState<TerminalFile[]>(initialFiles);
  const [session, setSession] = useState<SessionState>(EMPTY_SESSION); // 已判定的状态
  const [checking, setChecking] = useState(false);
  const [changedIds, setChangedIds] = useState<string[]>([]);
  const [justUpdated, setJustUpdated] = useState(false);
  const [status, setStatus] = useState<'active' | 'completed'>('active');
  const [decrease, setDecrease] = useState<string | null>(null);
  const [connOpen, setConnOpen] = useState(false);

  const sessionRef = useRef<SessionState>(EMPTY_SESSION);
  const evalTimer = useRef<number | null>(null);
  const flashTimer = useRef<number | null>(null);
  const decreaseTimer = useRef<number | null>(null);

  useEffect(() => {
    if (status !== 'active') return;
    const t = window.setInterval(() => setRemaining((r) => Math.max(0, r - 1)), 1000);
    return () => window.clearInterval(t);
  }, [status]);

  useEffect(
    () => () => {
      if (evalTimer.current) window.clearTimeout(evalTimer.current);
      if (flashTimer.current) window.clearTimeout(flashTimer.current);
      if (decreaseTimer.current) window.clearTimeout(decreaseTimer.current);
    },
    []
  );

  const progress = useMemo(
    () => computeProgress({ labId, ...session.flags, hintUsed: session.hintUsed }),
    [labId, session]
  );
  const completion = progress.completion;

  const persistRecord = (finalStatus: '已完成' | '已结束') => {
    const used = total - remaining;
    sessionStorage.setItem(
      'dtp_record',
      JSON.stringify({
        attemptId: attemptId ?? '128',
        labId,
        title: lab.title,
        scenario: lab.scenario,
        completion,
        status: finalStatus,
        duration: `${Math.floor(used / 60)} 分 ${String(used % 60).padStart(2, '0')} 秒`,
        at: '12-29 刚刚',
        items: progress.items,
      })
    );
  };

  const commit = (manual = false) => {
    const nextSession = sessionRef.current;
    const prev = computeProgress({ labId, ...session.flags, hintUsed: session.hintUsed });
    const next = computeProgress({ labId, ...nextSession.flags, hintUsed: nextSession.hintUsed });

    const prevMap = new Map(prev.items.map((i) => [i.id, i]));
    const changed = next.items
      .filter((i) => {
        const p = prevMap.get(i.id);
        return !p || p.met !== i.met || p.hintUsed !== i.hintUsed;
      })
      .map((i) => i.id);
    const dropped = next.items.filter((i) => {
      const p = prevMap.get(i.id);
      return !!p && p.met && !i.met;
    });

    setSession({ flags: { ...nextSession.flags }, hintUsed: { ...nextSession.hintUsed } });
    setChecking(false);
    setChangedIds(changed);
    setJustUpdated(true);
    if (flashTimer.current) window.clearTimeout(flashTimer.current);
    flashTimer.current = window.setTimeout(() => {
      setChangedIds([]);
      setJustUpdated(false);
    }, 2200);

    if (dropped.length > 0) {
      const text = `完成度下降：${dropped.map((d) => `「${d.title}」变为未达成`).join('、')}`;
      setDecrease(text);
      if (decreaseTimer.current) window.clearTimeout(decreaseTimer.current);
      decreaseTimer.current = window.setTimeout(() => setDecrease(null), 5000);
    }

    if (next.completion >= 100 && status === 'active') {
      setStatus('completed');
      persistRecord('已完成');
      message.success('实验完成：完成度 100%');
    } else if (manual) {
      message.success(changed.length > 0 ? `已完成检查：${changed.length} 项有变化` : '已完成检查：没有变化');
    }
  };

  const enqueueEvaluation = (delay: number) => {
    setChecking(true);
    if (evalTimer.current) window.clearTimeout(evalTimer.current);
    evalTimer.current = window.setTimeout(() => commit(false), delay);
  };

  const onOperation = (mutate: (flags: Flags) => Flags) => {
    if (status !== 'active') return;
    sessionRef.current = {
      ...sessionRef.current,
      flags: mutate({ ...sessionRef.current.flags }),
    };
    enqueueEvaluation(750);
  };

  const manualCheck = () => {
    if (status !== 'active' || checking) return;
    setChecking(true);
    if (evalTimer.current) window.clearTimeout(evalTimer.current);
    evalTimer.current = window.setTimeout(() => commit(true), 850);
  };

  const useHint = (cp: ProgressItem) => {
    if (session.hintUsed[cp.id]) return;
    appModal.confirm({
      title: '查看提示',
      content: `使用提示后，该检查点即使达成也只按 50% 权重计入完成度；若它已经达成，完成度会随之下降。确认查看？`,
      okText: '查看提示',
      cancelText: '取消',
      onOk: () => {
        sessionRef.current = {
          ...sessionRef.current,
          hintUsed: { ...sessionRef.current.hintUsed, [cp.id]: true },
        };
        enqueueEvaluation(600);
      },
    });
  };

  const endAttempt = () => {
    appModal.confirm({
      title: '结束本次尝试',
      content: `当前完成度 ${completion}%。结束后将按此记录，之后可以重新开始新的尝试。`,
      okText: '结束并记录',
      cancelText: '继续操作',
      okButtonProps: { danger: true },
      onOk: () => {
        persistRecord('已结束');
        navigate(`/workspace/${attemptId ?? '128'}/record`);
      },
    });
  };

  const addFile = (f: TerminalFile) => {
    setFiles((prev) => (prev.some((x) => x.path === f.path) ? prev : [...prev, f]));
  };

  const onSqlOperation = (sql: string, _result: SqlResult) => {
    const lower = sql.toLowerCase();
    onOperation((f) => ({
      hasBackup: f.hasBackup,
      restored: f.restored || /\binsert\b/.test(lower) || /\brestore\b/.test(lower),
      indexChecked: f.indexChecked || /show\s+index/.test(lower),
      opCount: f.opCount + 1,
    }));
  };

  const onTerminalOperation = (cmd: string) => {
    const c = cmd.trim();
    const lower = c.toLowerCase();
    onOperation((f) => ({
      hasBackup: f.hasBackup || (/mysqldump/.test(lower) && c.includes('>')),
      restored: f.restored || (/^mysql\b/.test(lower) && c.includes('<')) || /psql\b.*-f/.test(lower),
      indexChecked: f.indexChecked || /show\s+index/i.test(c),
      opCount: f.opCount + 1,
    }));
  };

  const steps = scenarioStepsFor(lab);
  const stepStates: Array<'done' | 'active' | 'pending'> =
    status === 'completed' ? ['done', 'done', 'done', 'done'] : ['done', 'done', 'active', 'pending'];

  const brief = (
    <Space direction="vertical" style={{ width: '100%' }} size="middle">
      <div style={{ border: '1px solid var(--line-soft)', borderRadius: 12, padding: '14px 16px', background: 'rgba(8,16,32,0.55)' }}>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: 14 }}>
          <div style={{ fontSize: 13, fontWeight: 600 }}>实验进度</div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            {checking ? (
              <span style={{ fontSize: 12, color: '#9fc2ff', display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                <Spin size="small" /> 正在检查…
              </span>
            ) : (
              <span className="dim" style={{ fontSize: 12 }}>
                {justUpdated ? '判定已更新 · 刚刚' : '完成度在每次操作后自动更新'}
              </span>
            )}
          </div>
        </div>
        <ScenarioFlow steps={steps} states={stepStates} />
      </div>

      <div>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: 10 }}>
          <Typography.Text strong>检查点实时状态</Typography.Text>
          <span className="dim" style={{ fontSize: 12 }}>
            查看提示后该项按 50% 权重计入完成度
          </span>
        </div>
        <div style={{ display: 'grid', gap: 10 }}>
          {progress.items.map((cp) => {
            const changed = changedIds.includes(cp.id);
            return (
              <div
                key={cp.id}
                style={{
                  border: `1px solid ${cp.met ? 'rgba(52,211,153,0.45)' : changed ? 'rgba(76,141,255,0.5)' : 'var(--line-soft)'}`,
                  borderRadius: 10,
                  padding: '12px 14px',
                  background: cp.met
                    ? 'rgba(52,211,153,0.06)'
                    : changed
                      ? 'rgba(76,141,255,0.07)'
                      : 'rgba(9,16,31,0.5)',
                  transition: 'background 0.3s ease, border-color 0.3s ease',
                }}
              >
                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10 }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                    <span
                      style={{
                        width: 24,
                        height: 24,
                        borderRadius: '50%',
                        display: 'grid',
                        placeItems: 'center',
                        fontSize: 12,
                        fontWeight: 700,
                        border: `1px solid ${cp.met ? '#34d399' : checking ? '#4c8dff' : '#33496e'}`,
                        color: cp.met ? '#34d399' : '#7b8fae',
                        background: cp.met ? 'rgba(52,211,153,0.12)' : 'transparent',
                      }}
                    >
                      {cp.met ? '✓' : '·'}
                    </span>
                    <span style={{ fontSize: 13.5, fontWeight: 600 }}>{cp.title}</span>
                    <span
                      className="mono"
                      style={{
                        fontSize: 11.5,
                        padding: '2px 7px',
                        borderRadius: 6,
                        background: 'rgba(76,141,255,0.12)',
                        color: '#9fc2ff',
                        border: '1px solid rgba(76,141,255,0.3)',
                      }}
                    >
                      权重 {Math.round(cp.weight * 100)}%
                    </span>
                    {cp.hintUsed && (
                      <span style={{ fontSize: 11.5, color: '#fcd34d' }}>提示 -50%</span>
                    )}
                    {changed && (
                      <span style={{ fontSize: 11.5, color: '#6ee7b7' }}>刚刚更新</span>
                    )}
                  </div>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                    <span
                      className="mono"
                      style={{ fontSize: 13, fontWeight: 600, color: cp.met ? '#6ee7b7' : '#64799a' }}
                    >
                      {cp.met ? `+${cp.contribution}%` : '未达成'}
                    </span>
                    {session.hintUsed[cp.id] ? (
                      <span style={{ fontSize: 12, color: '#fcd34d' }}>已使用提示</span>
                    ) : (
                      <Button size="small" onClick={() => useHint(cp)}>
                        查看提示
                      </Button>
                    )}
                  </div>
                </div>
                {session.hintUsed[cp.id] && (
                  <div className="muted" style={{ fontSize: 12.5, marginTop: 10, lineHeight: 1.75, paddingLeft: 34 }}>
                    {cp.hint}
                  </div>
                )}
              </div>
            );
          })}
        </div>
        {isDemo && completion < 100 && status === 'active' && (
          <div className="dim" style={{ fontSize: 12, marginTop: 12, lineHeight: 1.8 }}>
            提示：在终端执行 <span className="mono" style={{ color: '#9fc2ff' }}>mysqldump -u root -p app invoices &gt; /workspace/backup/invoices.sql</span> 可以完成第 1 项；
            之后用 <span className="mono" style={{ color: '#9fc2ff' }}>mysql -u root -p app &lt; /workspace/backup/invoices.sql</span> 还原，
            再用 <span className="mono" style={{ color: '#9fc2ff' }}>SHOW INDEX FROM invoices</span> 检查索引。
          </div>
        )}
      </div>
    </Space>
  );

  const topologyTab = (
    <div style={{ display: 'grid', gap: 14 }}>
      <TopologyDiagram kind="single" fault={isDemo && !session.flags.restored} />
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: 10 }}>
        <div className="stat-tile">
          <div className="stat-label">容器</div>
          <div className="mono" style={{ fontSize: 13, marginTop: 6, color: '#b9d2ff' }}>
            {topologyMetrics.container}
          </div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">引擎</div>
          <div className="stat-value" style={{ fontSize: 16 }}>
            {lab.db}
          </div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">连接数</div>
          <div className="stat-value" style={{ fontSize: 18 }}>
            {topologyMetrics.connections}
            <span className="dim" style={{ fontSize: 12, fontWeight: 400 }}> / {topologyMetrics.maxConnections}</span>
          </div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">磁盘占用</div>
          <div className="stat-value" style={{ fontSize: 18 }}>{topologyMetrics.diskPercent}%</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">binlog</div>
          <div className="stat-value" style={{ fontSize: 18, color: '#a78bfa' }}>{topologyMetrics.binlog}</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">{isDemo ? 'invoices 行数' : '当前行数'}</div>
          <div className="stat-value" style={{ fontSize: 18, color: isDemo && session.flags.restored ? '#34d399' : '#fbbf24' }}>
            {isDemo ? (session.flags.restored ? 528 : 0) : '—'}
          </div>
        </div>
      </div>
      <div className="muted" style={{ fontSize: 12.5, lineHeight: 1.8 }}>
        沙箱只属于本次尝试：独立 Docker bridge 网络、独立数据卷与工作区目录；用户经 SQL 工作台与终端访问，容器不直接暴露宿主机端口。
      </div>
    </div>
  );

  return (
    <div className="workspace-wrap fade-up">
      <div className="attempt-header">
        <div style={{ minWidth: 0 }}>
          <div style={{ fontSize: 15.5, fontWeight: 700 }}>{lab.title}</div>
          <div className="dim" style={{ fontSize: 12, marginTop: 3 }}>
            attempt #{attemptId} · {MODULES[lab.scenario].label}
          </div>
        </div>
        <span className={`state-pill ${status === 'completed' ? 'live' : 'busy'}`}>
          {status === 'completed' ? '已完成' : '进行中'}
        </span>
        <div style={{ marginLeft: 'auto', display: 'flex', alignItems: 'center', gap: 14 }}>
          <div style={{ textAlign: 'right' }}>
            <ScoreRing
              value={completion}
              size={74}
              stroke={7}
              suffix="%"
              caption="完成度"
              tone={decrease ? 'amber' : undefined}
            />
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4, alignItems: 'flex-end', minWidth: 92 }}>
            {checking ? (
              <span style={{ fontSize: 12, color: '#9fc2ff', display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                <Spin size="small" /> 正在检查…
              </span>
            ) : (
              <span className="dim" style={{ fontSize: 12 }}>
                {justUpdated ? '刚刚更新' : status === 'completed' ? '已完成' : '等待操作'}
              </span>
            )}
            <CountdownRing remaining={remaining} total={total} />
          </div>
          <Button icon={<ReloadOutlined />} loading={checking} onClick={manualCheck} disabled={status !== 'active'}>
            立即检查
          </Button>
          <Button icon={<ApiOutlined />} onClick={() => setConnOpen(true)}>
            连接信息
          </Button>
          {status === 'active' ? (
            <Button danger onClick={endAttempt}>
              结束尝试
            </Button>
          ) : (
            <Button type="primary" onClick={() => navigate(`/workspace/${attemptId ?? '128'}/record`)}>
              查看完成记录
            </Button>
          )}
        </div>
      </div>

      {decrease && (
        <Alert type="warning" showIcon style={{ marginBottom: 12 }} message={decrease} />
      )}

      {status === 'completed' && (
        <Alert
          type="success"
          showIcon
          style={{ marginBottom: 12 }}
          message="实验完成 · 完成度 100%"
          description="所有检查点均已达成（查看过提示的检查点按 50% 加权），结果已写入完成记录。"
          action={
            <Button size="small" type="primary" onClick={() => navigate(`/workspace/${attemptId ?? '128'}/record`)}>
              查看完成记录
            </Button>
          }
        />
      )}

      {remaining <= 600 && status === 'active' && (
        <Alert type="warning" showIcon style={{ marginBottom: 12 }} message="剩余时间不足 10 分钟，到期将按当前完成度自动记录" />
      )}

      <Tabs
        defaultActiveKey="brief"
        items={[
          { key: 'brief', label: '任务说明', children: <div className="tab-pane">{brief}</div> },
          {
            key: 'sql',
            label: 'SQL 工作台',
            children: (
              <div className="tab-pane">
                <SqlWorkbench restored={session.flags.restored} onOperation={onSqlOperation} />
              </div>
            ),
          },
          {
            key: 'terminal',
            label: '终端',
            children: (
              <div className="tab-pane">
                <TerminalPane
                  restored={session.flags.restored}
                  onNewFile={addFile}
                  onOperation={onTerminalOperation}
                />
              </div>
            ),
          },
          { key: 'er', label: 'ER 建模', children: <div className="tab-pane"><ErCanvas /></div> },
          {
            key: 'files',
            label: `工作区文件（${files.length}）`,
            children: (
              <div className="tab-pane">
                <FilesPane files={files} />
              </div>
            ),
          },
          { key: 'topology', label: '拓扑视图', children: <div className="tab-pane">{topologyTab}</div> },
        ]}
      />

      <Drawer title="连接信息" open={connOpen} onClose={() => setConnOpen(false)} width={400}>
        <Descriptions bordered column={1} size="small">
          <Descriptions.Item label="角色">{isDemo ? 'primary' : 'primary'}</Descriptions.Item>
          <Descriptions.Item label="容器">dtp-a{attemptId ?? '128'}-primary</Descriptions.Item>
          <Descriptions.Item label="主机 / 网络">dtp-net-a{attemptId ?? '128'}（仅沙箱内可达）</Descriptions.Item>
          <Descriptions.Item label="账号">root（口令由平台托管，不在页面展示）</Descriptions.Item>
          <Descriptions.Item label="端口直连">未开启</Descriptions.Item>
        </Descriptions>
        <Typography.Paragraph type="secondary" style={{ marginTop: 12 }}>
          端口直连关闭时不提供宿主机端口；使用 SQL 工作台与终端即可操作数据库。
        </Typography.Paragraph>
      </Drawer>
    </div>
  );
}
