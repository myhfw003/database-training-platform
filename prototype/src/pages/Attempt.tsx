import { useEffect, useMemo, useState } from 'react';
import {
  Alert,
  Button,
  Descriptions,
  Drawer,
  Modal,
  Space,
  Tabs,
  Typography,
} from 'antd';
import { ApiOutlined } from '@ant-design/icons';
import { useNavigate, useParams } from 'react-router-dom';
import {
  checkpointsOfT2,
  findTask,
  initialFiles,
  scenarioStepsT2,
  topologyMetrics,
  type TerminalFile,
} from '../mocks/data';
import SqlWorkbench from '../components/SqlWorkbench';
import TerminalPane from '../components/TerminalPane';
import ErCanvas from '../components/ErCanvas';
import FilesPane from '../components/FilesPane';
import ScenarioFlow from '../components/diagrams/ScenarioFlow';
import TopologyDiagram from '../components/diagrams/TopologyDiagram';
import { MODULES } from '../mocks/data';

function fmt(sec: number): string {
  const m = Math.floor(sec / 60);
  const s = sec % 60;
  return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}

function CountdownRing({ remaining, total }: { remaining: number; total: number }) {
  const size = 54;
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
        style={{
          position: 'absolute',
          inset: 0,
          display: 'grid',
          placeItems: 'center',
          fontSize: 11.5,
          fontWeight: 600,
          color: warn ? '#fcd34d' : '#c7d8f2',
        }}
      >
        {fmt(remaining)}
      </div>
    </div>
  );
}

export default function Attempt() {
  const { attemptId } = useParams();
  const navigate = useNavigate();
  const task = findTask('t2');
  const [status, setStatus] = useState<'in_progress' | 'grading'>('in_progress');
  const [remaining, setRemaining] = useState(45 * 60);
  const [files, setFiles] = useState<TerminalFile[]>(initialFiles);
  const [hintUsed, setHintUsed] = useState<Record<string, boolean>>({});
  const [connOpen, setConnOpen] = useState(false);
  const [gradingStep, setGradingStep] = useState(0);

  const total = 45 * 60;

  useEffect(() => {
    if (status !== 'in_progress') return;
    const t = window.setInterval(() => setRemaining((r) => Math.max(0, r - 1)), 1000);
    return () => window.clearInterval(t);
  }, [status]);

  useEffect(() => {
    if (status !== 'grading') return;
    const timers = [
      window.setTimeout(() => setGradingStep(1), 380),
      window.setTimeout(() => setGradingStep(2), 760),
      window.setTimeout(() => setGradingStep(3), 1140),
    ];
    const t = window.setTimeout(() => navigate(`/attempts/${attemptId ?? '128'}/result`), 1750);
    return () => {
      timers.forEach((x) => window.clearTimeout(x));
      window.clearTimeout(t);
    };
  }, [status, navigate, attemptId]);

  const addFile = (f: TerminalFile) => {
    setFiles((prev) => (prev.some((x) => x.path === f.path) ? prev : [...prev, f]));
  };

  const submit = () => {
    Modal.confirm({
      title: '提交评分',
      content: '提交后将冻结当前工作区与 ER 模型，不可再次编辑。确认提交？',
      okText: '确认提交',
      cancelText: '再检查一下',
      onOk: () => {
        setGradingStep(0);
        setStatus('grading');
      },
    });
  };

  const brief = useMemo(
    () => (
      <Space direction="vertical" style={{ width: '100%' }} size="middle">
        <div
          style={{
            border: '1px solid var(--line-soft)',
            borderRadius: 12,
            padding: '14px 16px',
            background: 'rgba(8,16,32,0.55)',
          }}
        >
          <div style={{ fontSize: 13, fontWeight: 600, marginBottom: 14 }}>任务进度</div>
          <ScenarioFlow steps={scenarioStepsT2} states={['done', 'done', 'active', 'pending']} />
        </div>

        <div>
          <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: 10 }}>
            <Typography.Text strong>检查点与提示</Typography.Text>
            <span className="dim" style={{ fontSize: 12 }}>
              查看提示后，该检查点通过时最高得 50% 权重分
            </span>
          </div>
          <div style={{ display: 'grid', gap: 10 }}>
            {checkpointsOfT2.map((cp) => (
              <div
                key={cp.id}
                style={{
                  border: '1px solid var(--line-soft)',
                  borderRadius: 10,
                  padding: '12px 14px',
                  background: 'rgba(9,16,31,0.5)',
                }}
              >
                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10 }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                    <span
                      className="mono"
                      style={{
                        fontSize: 11.5,
                        padding: '2px 7px',
                        borderRadius: 6,
                        background: 'rgba(76,141,255,0.14)',
                        color: '#9fc2ff',
                        border: '1px solid rgba(76,141,255,0.35)',
                      }}
                    >
                      权重 {cp.weight}
                    </span>
                    <span style={{ fontSize: 13.5, fontWeight: 600 }}>{cp.title}</span>
                  </div>
                  {hintUsed[cp.id] ? (
                    <span style={{ fontSize: 12, color: '#fcd34d' }}>已使用提示</span>
                  ) : (
                    <Button
                      size="small"
                      onClick={() =>
                        Modal.confirm({
                          title: '查看提示',
                          content: `使用提示后，该检查点通过时最高只能获得 50% 的权重分（原权重 ${cp.weight}）。确认查看？`,
                          okText: '查看提示',
                          cancelText: '取消',
                          onOk: () => setHintUsed((prev) => ({ ...prev, [cp.id]: true })),
                        })
                      }
                    >
                      查看提示
                    </Button>
                  )}
                </div>
                {hintUsed[cp.id] && (
                  <div className="muted" style={{ fontSize: 12.5, marginTop: 10, lineHeight: 1.75 }}>
                    {cp.hint}
                  </div>
                )}
              </div>
            ))}
          </div>
        </div>
      </Space>
    ),
    [hintUsed]
  );

  const topologyTab = (
    <div style={{ display: 'grid', gap: 14 }}>
      <TopologyDiagram kind="single" fault />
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
            {topologyMetrics.engine}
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
          <div className="stat-value" style={{ fontSize: 18 }}>
            {topologyMetrics.diskPercent}%
          </div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">binlog</div>
          <div className="stat-value" style={{ fontSize: 18, color: '#a78bfa' }}>
            {topologyMetrics.binlog}
          </div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">invoices 行数</div>
          <div className="stat-value" style={{ fontSize: 18, color: '#fbbf24' }}>
            {topologyMetrics.rowCount}
          </div>
        </div>
      </div>
      <div className="muted" style={{ fontSize: 12.5, lineHeight: 1.8 }}>
        沙箱只属于本次尝试：一个独立的 Docker bridge 网络、一个 MySQL 容器、一个工作区目录。
        学生经 SQL 工作台与终端访问，容器不直接暴露到宿主机端口。
      </div>
    </div>
  );

  return (
    <div className="workspace-wrap fade-up">
      <div className="attempt-header">
        <div>
          <div style={{ fontSize: 15.5, fontWeight: 700 }}>{task?.title ?? '任务'}</div>
          <div className="dim" style={{ fontSize: 12, marginTop: 3 }}>
            attempt #{attemptId} · {MODULES[task?.module ?? 'backup'].label}
          </div>
        </div>
        <span className={`state-pill ${status === 'grading' ? 'busy' : 'live'}`}>
          {status === 'grading' ? '评分中…' : <><i />进行中</>}
        </span>
        <div style={{ marginLeft: 'auto', display: 'flex', alignItems: 'center', gap: 12 }}>
          <CountdownRing remaining={remaining} total={total} />
          <Button icon={<ApiOutlined />} onClick={() => setConnOpen(true)}>
            连接信息
          </Button>
          <Button type="primary" onClick={submit} disabled={status !== 'in_progress'}>
            {status === 'grading' ? '评分中…' : '提交评分'}
          </Button>
        </div>
      </div>

      {remaining <= 600 && status === 'in_progress' && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 12 }}
          message="剩余时间不足 10 分钟，到期将自动提交评分"
        />
      )}

      <Tabs
        defaultActiveKey="brief"
        items={[
          { key: 'brief', label: '任务说明', children: <div className="tab-pane">{brief}</div> },
          { key: 'sql', label: 'SQL 工作台', children: <div className="tab-pane"><SqlWorkbench /></div> },
          { key: 'terminal', label: '终端', children: <div className="tab-pane"><TerminalPane onNewFile={addFile} /></div> },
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
          <Descriptions.Item label="角色">primary</Descriptions.Item>
          <Descriptions.Item label="容器">dtp-a{attemptId ?? '128'}-primary</Descriptions.Item>
          <Descriptions.Item label="主机 / 网络">dtp-net-a{attemptId ?? '128'}（仅沙箱内可达）</Descriptions.Item>
          <Descriptions.Item label="账号">root（口令由平台托管，不在页面展示）</Descriptions.Item>
          <Descriptions.Item label="端口直连">未开启</Descriptions.Item>
        </Descriptions>
        <Typography.Paragraph type="secondary" style={{ marginTop: 12 }}>
          端口直连关闭时不提供宿主机端口；使用 SQL 工作台与终端即可操作数据库。
        </Typography.Paragraph>
      </Drawer>

      <Modal open={status === 'grading'} title="正在评分" footer={null} closable={false} maskClosable={false} keyboard={false} width={460}>
        <div style={{ display: 'grid', gap: 10, paddingTop: 6 }}>
          {[
            ['fileExists', '备份文件存在'],
            ['sqlAssert', '订单行数已恢复'],
            ['schemaAssert', '索引完整'],
          ].map(([validator, title], i) => {
            const done = gradingStep > i;
            const running = gradingStep === i;
            return (
              <div
                key={title}
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  gap: 10,
                  padding: '8px 12px',
                  borderRadius: 10,
                  border: `1px solid ${done ? 'rgba(52,211,153,0.4)' : running ? 'rgba(76,141,255,0.5)' : 'var(--line-soft)'}`,
                  background: done ? 'rgba(52,211,153,0.06)' : running ? 'rgba(76,141,255,0.08)' : 'transparent',
                }}
              >
                <span
                  style={{
                    width: 22,
                    height: 22,
                    borderRadius: '50%',
                    display: 'grid',
                    placeItems: 'center',
                    fontSize: 11,
                    color: done ? '#34d399' : running ? '#8fb8ff' : '#64799a',
                    border: `1px solid ${done ? '#34d399' : running ? '#4c8dff' : '#22375b'}`,
                  }}
                >
                  {done ? '✓' : i + 1}
                </span>
                <div style={{ flex: 1 }}>
                  <div style={{ fontSize: 13 }}>{title}</div>
                  <div className="mono" style={{ fontSize: 11, color: '#7d94b8' }}>
                    {validator}
                  </div>
                </div>
                <span style={{ fontSize: 11.5, color: done ? '#6ee7b7' : running ? '#9fc2ff' : '#64799a' }}>
                  {done ? '已完成' : running ? '校验中…' : '等待'}
                </span>
              </div>
            );
          })}
        </div>
      </Modal>
    </div>
  );
}
