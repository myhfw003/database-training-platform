import { analyzeSql, explainInfo, type SqlResult } from '../../mocks/data';

function Chip({ label, value, tone }: { label: string; value: string; tone: 'good' | 'warn' | 'bad' | 'info' | 'muted' }) {
  const colors: Record<typeof tone, { c: string; b: string }> = {
    good: { c: '#6ee7b7', b: 'rgba(52,211,153,0.35)' },
    warn: { c: '#fcd34d', b: 'rgba(251,191,36,0.4)' },
    bad: { c: '#fda4af', b: 'rgba(251,113,133,0.4)' },
    info: { c: '#93c5fd', b: 'rgba(76,141,255,0.4)' },
    muted: { c: '#9fb8dd', b: '#22375b' },
  };
  const col = colors[tone];
  return (
    <div className="stat-tile">
      <div className="stat-label">{label}</div>
      <div style={{ marginTop: 4 }}>
        <span
          style={{
            display: 'inline-block',
            fontSize: 12,
            padding: '2px 8px',
            borderRadius: 6,
            color: col.c,
            border: `1px solid ${col.b}`,
            background: 'rgba(9,16,31,0.6)',
          }}
        >
          {value}
        </span>
      </div>
    </div>
  );
}

function ExplainDiagram() {
  const nodes = [
    { title: '你的查询', sub: 'SELECT … WHERE customer_id=?' },
    { title: '优化器', sub: `估算代价 ${explainInfo.cost}` },
    { title: '访问 invoices', sub: 'type = range' },
    { title: `命中 ${explainInfo.index}`, sub: `扫描约 ${explainInfo.scannedRows} 行` },
  ];
  return (
    <div style={{ marginTop: 14 }}>
      <div className="muted" style={{ fontSize: 12, marginBottom: 8 }}>
        执行计划路径
      </div>
      <div style={{ display: 'flex', alignItems: 'center', gap: 0, flexWrap: 'wrap' }}>
        {nodes.map((n, i) => (
          <div key={n.title} style={{ display: 'flex', alignItems: 'center' }}>
            <div
              style={{
                border: '1px solid #2a4a7c',
                background: '#0d1b34',
                borderRadius: 8,
                padding: '8px 12px',
                minWidth: 112,
              }}
            >
              <div style={{ fontSize: 12.5, fontWeight: 600, color: '#dbeafe' }}>{n.title}</div>
              <div className="mono" style={{ fontSize: 10.5, color: '#7d94b8', marginTop: 3 }}>
                {n.sub}
              </div>
            </div>
            {i < nodes.length - 1 && (
              <svg width="34" height="18" viewBox="0 0 34 18" style={{ flexShrink: 0 }}>
                <line x1="2" y1="9" x2="28" y2="9" stroke="#4c8dff" strokeWidth="1.6" className="flow-dash" />
                <path d="M26 4l6 5-6 5" fill="none" stroke="#4c8dff" strokeWidth="1.6" />
              </svg>
            )}
          </div>
        ))}
      </div>
      <div style={{ marginTop: 10, display: 'flex', alignItems: 'center', gap: 10 }}>
        <span className="muted" style={{ fontSize: 12, width: 96 }}>
          过滤后行数比
        </span>
        <div style={{ flex: 1, height: 8, background: '#16253f', borderRadius: 4, overflow: 'hidden', maxWidth: 360 }}>
          <div style={{ width: `${explainInfo.filteredPercent}%`, height: '100%', background: 'linear-gradient(90deg,#4c8dff,#34d399)' }} />
        </div>
        <span className="mono" style={{ fontSize: 12, color: '#a7f3d0' }}>
          {explainInfo.filteredPercent}%
        </span>
      </div>
    </div>
  );
}

export default function SqlFeedback({ sql, result }: { sql: string; result: SqlResult }) {
  const a = analyzeSql(sql);
  const isExplain = a.statement === 'EXPLAIN';
  return (
    <div
      className="fade-up"
      style={{
        marginTop: 14,
        border: '1px solid var(--line)',
        borderRadius: 12,
        padding: '14px 16px',
        background: 'rgba(8,16,32,0.65)',
      }}
    >
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 10 }}>
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#4c8dff" strokeWidth="1.8" strokeLinecap="round">
          <circle cx="12" cy="12" r="9" />
          <path d="M12 11v6M12 7.5v.5" />
        </svg>
        <span style={{ fontWeight: 600, fontSize: 13.5 }}>这条语句发生了什么</span>
        <span className="muted" style={{ fontSize: 12 }}>
          耗时 {result.elapsedMs} ms
          {result.affected !== undefined ? ` · 影响 ${result.affected} 行` : ''}
        </span>
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: 10 }}>
        <Chip label="语句类型" value={a.statement} tone="info" />
        <Chip label="目标对象" value={a.target} tone="muted" />
        <Chip label="写入 binlog" value={a.writesBinlog ? '是（可时间点恢复）' : '否'} tone={a.writesBinlog ? 'good' : 'muted'} />
        <Chip label="事务内可回滚" value={a.rollbackable ? '可以 ROLLBACK' : '不可回滚'} tone={a.rollbackable ? 'good' : 'bad'} />
        <Chip label="锁范围" value={a.lock} tone={a.lock.startsWith('无') ? 'muted' : 'warn'} />
      </div>
      <div
        style={{
          marginTop: 12,
          fontSize: 12.5,
          lineHeight: 1.7,
          color: '#b6c8e4',
          borderLeft: '2px solid #2a4a7c',
          paddingLeft: 10,
        }}
      >
        {a.note}
      </div>
      {isExplain && <ExplainDiagram />}
    </div>
  );
}
