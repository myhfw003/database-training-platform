import { useCallback, useEffect, useState } from 'react';
import { Alert, Button, Space, Tag, Typography } from 'antd';
import { api } from '../api';

type Replication = { status: 'ok' | 'error' | 'unavailable' | string; summary: string; details?: Record<string, unknown> };
type TopologyRole = { role: string; engine: string; state: string; replication: Replication | null };
type TopologyInfo = {
  attemptId: number;
  topology: string;
  dbEngine: string | null;
  status: string;
  roles: TopologyRole[];
  refreshedAt: string;
};

const STATE_COLORS: Record<string, string> = {
  ready: '#52c41a',
  active: '#52c41a',
  stopped: '#ff4d4f',
  created: '#4c8dff',
};
const REPLICATION_COLORS: Record<string, string> = {
  ok: '#52c41a',
  error: '#ff4d4f',
  unavailable: '#faad14',
};

const TOPOLOGY_NAMES: Record<string, string> = {
  single: '单节点',
  'mysql-replication': 'MySQL 一主一从',
  'pg-replication': 'PostgreSQL 主备',
  migration: '同构/异构迁移',
};

export default function TopologyDiagram({
  attemptId,
  refreshKey = 0,
}: {
  attemptId: number;
  refreshKey?: number;
}) {
  const [info, setInfo] = useState<TopologyInfo | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const data = await api<TopologyInfo>(`/api/v1/attempts/${attemptId}/topology`);
      setInfo(data);
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : '拓扑状态加载失败');
    } finally {
      setLoading(false);
    }
  }, [attemptId]);

  // 每 5 秒刷新容器与复制线程状态（F-03-11 / F-11-02）
  useEffect(() => {
    void load();
    const timer = window.setInterval(() => void load(), 5000);
    return () => window.clearInterval(timer);
  }, [load, refreshKey]);

  if (error && !info) {
    return <Alert type="warning" showIcon message={error} />;
  }
  if (!info) {
    return <Typography.Text type="secondary">拓扑状态加载中…</Typography.Text>;
  }

  const roles = info.roles;
  const nodeW = 170;
  const nodeH = 92;
  const gap = 120;
  const width = Math.max(360, roles.length * nodeW + (roles.length - 1) * gap + 80);
  const height = 250;
  const replicationRole = info.topology === 'mysql-replication' ? 'replica' : info.topology === 'pg-replication' ? 'primary' : null;
  const rep = replicationRole ? roles.find((r) => r.role === replicationRole)?.replication ?? null : null;
  const repColor = rep ? REPLICATION_COLORS[rep.status] ?? '#faad14' : '#8c8c8c';

  const xOf = (idx: number) => 40 + idx * (nodeW + gap);
  const yOf = 60;

  return (
    <Space direction="vertical" style={{ width: '100%' }} size={8}>
      <Space wrap>
        <Tag color="blue">{TOPOLOGY_NAMES[info.topology] ?? info.topology}</Tag>
        <Typography.Text type="secondary">
          每 5 秒自动刷新 · 最近刷新 {new Date(info.refreshedAt).toLocaleTimeString()}
        </Typography.Text>
        <Button size="small" loading={loading} onClick={() => void load()}>
          立即刷新
        </Button>
      </Space>
      <div style={{ overflowX: 'auto', border: '1px solid rgba(255,255,255,0.12)', borderRadius: 8, background: '#0b1220' }}>
        <svg width={width} height={height} role="img" aria-label="实验环境拓扑图">
          <defs>
            <marker id="dtp-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
              <path d="M 0 0 L 10 5 L 0 10 z" fill="#4c8dff" />
            </marker>
          </defs>
          {roles.map((role, idx) => {
            const x = xOf(idx);
            const stateColor = STATE_COLORS[role.state] ?? '#8c8c8c';
            return (
              <g key={role.role}>
                {idx < roles.length - 1 && (
                  <line
                    x1={x + nodeW}
                    y1={yOf + nodeH / 2}
                    x2={xOf(idx + 1) - 6}
                    y2={yOf + nodeH / 2}
                    stroke="#4c8dff"
                    strokeWidth={2}
                    markerEnd="url(#dtp-arrow)"
                  />
                )}
                <rect x={x} y={yOf} width={nodeW} height={nodeH} rx={10} fill="#111a2e" stroke={stateColor} strokeWidth={2} />
                <text x={x + nodeW / 2} y={yOf + 24} textAnchor="middle" fill="#e6f0ff" fontSize={14} fontWeight={600}>
                  {role.role}
                </text>
                <text x={x + nodeW / 2} y={yOf + 44} textAnchor="middle" fill="#9fb8e0" fontSize={12}>
                  {role.engine} · {role.state}
                </text>
                <circle cx={x + 16} cy={yOf + 16} r={5} fill={stateColor} />
                {role.replication && (
                  <>
                    <rect x={x + 8} y={yOf + 56} width={nodeW - 16} height={26} rx={5} fill="rgba(0,0,0,0.35)" />
                    <text
                      x={x + nodeW / 2}
                      y={yOf + 73}
                      textAnchor="middle"
                      fill={REPLICATION_COLORS[role.replication.status] ?? '#faad14'}
                      fontSize={11}
                    >
                      {role.replication.summary.length > 26 ? `${role.replication.summary.slice(0, 26)}…` : role.replication.summary}
                    </text>
                  </>
                )}
              </g>
            );
          })}
          {info.topology === 'migration' && (
            <text x={xOf(0) + nodeW + gap / 2} y={yOf + nodeH / 2 - 10} textAnchor="middle" fill="#9fb8e0" fontSize={12}>
              迁移
            </text>
          )}
          {(info.topology === 'mysql-replication' || info.topology === 'pg-replication') && (
            <text x={xOf(0) + nodeW + gap / 2} y={yOf + nodeH / 2 - 10} textAnchor="middle" fill={repColor} fontSize={12}>
              {rep ? (rep.status === 'ok' ? '复制正常' : rep.status === 'error' ? '复制异常' : '状态不可用') : '复制状态未知'}
            </text>
          )}
        </svg>
      </div>
      {rep && (
        <Alert
          type={rep.status === 'ok' ? 'success' : rep.status === 'error' ? 'error' : 'warning'}
          showIcon
          message={`复制线程状态：${rep.summary}`}
          description={
            rep.details && Object.keys(rep.details).length > 0 ? (
              <Space wrap size={8}>
                {Object.entries(rep.details).map(([k, v]) => (
                  <Tag key={k}>
                    {k}: {String(v ?? '—')}
                  </Tag>
                ))}
              </Space>
            ) : undefined
          }
        />
      )}
    </Space>
  );
}
