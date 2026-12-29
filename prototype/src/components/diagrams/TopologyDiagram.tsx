import { migrationMapping, replicationMetrics, topologyMetrics } from '../../mocks/data';

type Kind = 'single' | 'replication' | 'migration';

function Cylinder({
  x,
  y,
  w,
  h,
  title,
  sub,
  accent = '#4c8dff',
  rows = 3,
}: {
  x: number;
  y: number;
  w: number;
  h: number;
  title: string;
  sub?: string;
  accent?: string;
  rows?: number;
}) {
  const rx = w / 2;
  const topH = 16;
  const body = `M${x} ${y + topH / 2} v${h - topH} c0 8 ${rx * 0.6} 12 ${rx} 12 s${rx} -4 ${rx} -12 v${-(h - topH)}`;
  const lines = Array.from({ length: rows }, (_, i) => y + topH + 22 + i * 18);
  return (
    <g>
      <path d={`${body} Z`} fill="#0e1e3a" stroke={accent} strokeWidth="1.4" />
      <ellipse cx={x + rx} cy={y + topH / 2} rx={rx} ry={topH / 2} fill="#12294d" stroke={accent} strokeWidth="1.4" />
      <text x={x + rx} y={y + topH / 2 + 4} textAnchor="middle" fill="#dbeafe" fontSize="11" fontWeight="600" fontFamily="Consolas, monospace">
        {title}
      </text>
      {lines.slice(0, Math.floor((h - topH - 28) / 18)).map((ly, i) => (
        <line key={i} x1={x + 18} y1={ly} x2={x + w - 18} y2={ly} stroke={accent} strokeOpacity="0.28" strokeWidth="1" />
      ))}
      {sub && (
        <text x={x + rx} y={y + h + 18} textAnchor="middle" fill="#8da2c0" fontSize="11.5">
          {sub}
        </text>
      )}
    </g>
  );
}

function Badge({ x, y, text, tone = '#38bdf8', width }: { x: number; y: number; text: string; tone?: string; width?: number }) {
  const w = width ?? Math.max(64, text.length * 10.5 + 20);
  return (
    <g>
      <rect x={x} y={y} width={w} height={24} rx={12} fill="rgba(9,16,31,0.9)" stroke={tone} strokeOpacity="0.55" />
      <circle cx={x + 12} cy={y + 12} r={3} fill={tone} />
      <text x={x + 21} y={y + 16} fill="#c7d8f2" fontSize="10.5">
        {text}
      </text>
    </g>
  );
}

export default function TopologyDiagram({
  kind = 'single',
  compact = false,
  fault = true,
}: {
  kind?: Kind;
  compact?: boolean;
  fault?: boolean;
}) {
  const h = compact ? 200 : 270;
  const m = topologyMetrics;

  return (
    <div className="grid-bg" style={{ borderRadius: 12, overflow: 'hidden', border: '1px solid var(--line)' }}>
      <svg viewBox={`0 0 640 ${h}`} width="100%" style={{ display: 'block' }} role="img" aria-label="数据库拓扑示意图">
        <defs>
          <marker id="topo-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
            <path d="M0 0L10 5L0 10z" fill="#4c8dff" />
          </marker>
        </defs>
        <rect x="0" y="0" width="640" height={h} fill="transparent" />

        {/* 用户会话 */}
        <g>
          <rect x="24" y={h / 2 - 46} width="128" height="92" rx="12" fill="#0f1d38" stroke="#27426d" />
          <rect x="24" y={h / 2 - 46} width="128" height="24" rx="12" fill="#152b4d" />
          <text x="38" y={h / 2 - 30} fill="#9fb8dd" fontSize="11">
            你的会话
          </text>
          <text x="38" y={h / 2 - 4} fill="#7dd3fc" fontSize="10.5" fontFamily="Consolas, monospace">
            SQL 工作台
          </text>
          <text x="38" y={h / 2 + 12} fill="#7dd3fc" fontSize="10.5" fontFamily="Consolas, monospace">
            Web 终端
          </text>
          <text x="38" y={h / 2 + 32} fill="#64799a" fontSize="10" fontFamily="Consolas, monospace">
            student@dtp
          </text>
        </g>

        {kind === 'single' && (
          <>
            <path d={`M152 ${h / 2} H 236`} stroke="#4c8dff" strokeWidth="1.8" fill="none" className="flow-dash" markerEnd="url(#topo-arrow)" />
            <text x="194" y={h / 2 - 10} textAnchor="middle" fill="#8da2c0" fontSize="10.5">
              SQL / 命令
            </text>
            <Cylinder x={238} y={h / 2 - 84} w={164} h={130} title="primary" sub={`${m.engine} · ${m.container}`} rows={5} />
            {fault && (
              <g>
                <rect x="272" y="16" width="188" height="30" rx="15" fill="rgba(251,191,36,0.1)" stroke="rgba(251,191,36,0.55)" />
                <circle cx="290" cy="31" r="4" fill="#fbbf24" className="pulse-dot" />
                <text x="302" y="35" fill="#fcd34d" fontSize="11">
                  故障点：invoices 已被清空
                </text>
                <path d="M320 46v18" stroke="#fbbf24" strokeOpacity="0.5" strokeDasharray="3 4" />
              </g>
            )}
            <path d={`M402 ${h / 2 - 16} H 462`} stroke="#38bdf8" strokeWidth="1.6" fill="none" className="flow-dash" markerEnd="url(#topo-arrow)" />
            <text x="432" y={h / 2 - 26} textAnchor="middle" fill="#8da2c0" fontSize="10.5">
              备份
            </text>
            <g>
              <rect x="466" y={h / 2 - 46} width="148" height="84" rx="12" fill="#0f1d38" stroke="#27426d" />
              <text x="480" y={h / 2 - 24} fill="#9fb8dd" fontSize="11">
                工作区文件
              </text>
              <text x="480" y={h / 2 - 2} fill="#7dd3fc" fontSize="10.5" fontFamily="Consolas, monospace">
                /workspace/backup/
              </text>
              <text x="480" y={h / 2 + 16} fill="#64799a" fontSize="10.5" fontFamily="Consolas, monospace">
                invoices.sql
              </text>
            </g>
            {/* 指标徽章 */}
            <Badge x={236} y={h - 44} text={`连接 ${m.connections}/${m.maxConnections}`} tone="#34d399" width={108} />
            <Badge x={352} y={h - 44} text={`磁盘 ${m.diskPercent}%`} tone="#38bdf8" width={84} />
            <Badge x={444} y={h - 44} text={`binlog ${m.binlog}`} tone="#a78bfa" width={94} />
            <Badge x={546} y={h - 44} text={`${m.rowCount} 行`} tone="#4c8dff" width={68} />
          </>
        )}

        {kind === 'replication' && (
          <>
            <path d={`M152 ${h / 2} H 196`} stroke="#4c8dff" strokeWidth="1.6" fill="none" className="flow-dash" markerEnd="url(#topo-arrow)" />
            <Cylinder x={200} y={h / 2 - 88} w={150} h={140} title="master" sub={`server_id=${replicationMetrics.serverId.master}`} accent="#4c8dff" rows={5} />
            <path d={`M352 ${h / 2 - 20} H 446`} stroke="#38bdf8" strokeWidth="1.8" fill="none" className="flow-dash" markerEnd="url(#topo-arrow)" />
            <text x="398" y={h / 2 - 32} textAnchor="middle" fill="#8da2c0" fontSize="10.5">
              binlog 流
            </text>
            <Cylinder x={450} y={h / 2 - 88} w={150} h={140} title="replica" sub={`server_id=${replicationMetrics.serverId.replica}`} accent="#38bdf8" rows={5} />
            <Badge x={196} y={h - 42} text={`IO 线程 ${replicationMetrics.ioRunning ? 'Running' : 'Stopped'}`} tone="#34d399" width={130} />
            <Badge x={334} y={h - 42} text={`SQL 线程 ${replicationMetrics.sqlRunning ? 'Running' : 'Stopped'}`} tone="#34d399" width={136} />
            <Badge x={478} y={h - 44} text={`延迟 ${replicationMetrics.lagSeconds}s`} tone="#fbbf24" width={98} />
            {fault && (
              <g>
                <rect x="420" y="18" width="188" height="30" rx="15" fill="rgba(251,191,36,0.1)" stroke="rgba(251,191,36,0.55)" />
                <circle cx="438" cy="33" r="4" fill="#fbbf24" className="pulse-dot" />
                <text x="450" y="37" fill="#fcd34d" fontSize="11">
                  故障点：SQL 线程已停止
                </text>
              </g>
            )}
          </>
        )}

        {kind === 'migration' && (
          <>
            <path d={`M152 ${h / 2} H 192`} stroke="#4c8dff" strokeWidth="1.6" fill="none" className="flow-dash" markerEnd="url(#topo-arrow)" />
            <Cylinder x={196} y={h / 2 - 88} w={146} h={140} title="source" sub="MySQL 8.4 · app" accent="#4c8dff" rows={5} />
            <path d={`M344 ${h / 2 - 20} H 448`} stroke="#fbbf24" strokeWidth="1.8" fill="none" className="flow-dash" markerEnd="url(#topo-arrow)" />
            <text x="396" y={h / 2 - 32} textAnchor="middle" fill="#fcd34d" fontSize="10.5">
              你的迁移操作
            </text>
            <Cylinder x={452} y={h / 2 - 88} w={146} h={140} title="target" sub="PostgreSQL · app" accent="#a78bfa" rows={5} />
            {migrationMapping.map((mm, i) => (
              <Badge key={mm.from} x={24 + i * 206} y={h - 44} text={`${mm.from} → ${mm.to}`} tone="#a78bfa" width={196} />
            ))}
          </>
        )}
      </svg>
    </div>
  );
}
