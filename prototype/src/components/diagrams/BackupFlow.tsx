import type { TerminalFile } from '../../mocks/data';

export default function BackupFlow({ file }: { file: TerminalFile }) {
  const box = (title: string, sub: string, tone: string) => (
    <div
      style={{
        border: `1px solid ${tone}55`,
        background: 'rgba(13,27,52,0.9)',
        borderRadius: 10,
        padding: '8px 12px',
        minWidth: 150,
      }}
    >
      <div style={{ fontSize: 12.5, fontWeight: 600, color: '#dbeafe' }}>{title}</div>
      <div className="mono" style={{ fontSize: 10.5, color: tone, marginTop: 3, wordBreak: 'break-all' }}>
        {sub}
      </div>
    </div>
  );
  const arrow = (label: string) => (
    <div style={{ display: 'flex', alignItems: 'center', gap: 6, padding: '0 6px' }}>
      <span className="dim" style={{ fontSize: 11 }}>
        {label}
      </span>
      <svg width="30" height="16" viewBox="0 0 30 16">
        <line x1="1" y1="8" x2="24" y2="8" stroke="#38bdf8" strokeWidth="1.6" className="flow-dash" />
        <path d="M22 3l6 5-6 5" fill="none" stroke="#38bdf8" strokeWidth="1.6" />
      </svg>
    </div>
  );
  return (
    <div className="fade-up" style={{ marginTop: 12, border: '1px solid var(--line)', borderRadius: 12, padding: 14, background: 'rgba(8,16,32,0.65)' }}>
      <div style={{ fontSize: 13, fontWeight: 600, marginBottom: 10 }}>备份过程</div>
      <div style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', rowGap: 10 }}>
        {box('源表 invoices', '528 行 · 0.4 MB', '#4c8dff')}
        {arrow('mysqldump')}
        {box('逻辑备份文件', file.path, '#38bdf8')}
        {arrow('已保存')}
        {box('提交时归档', `${file.size} · 记入清单`, '#34d399')}
      </div>
      <div className="muted" style={{ fontSize: 12, marginTop: 10, lineHeight: 1.7 }}>
        逻辑备份是一组可重放的 SQL 语句。还原时注意：备份里是否包含 DROP TABLE、备份时的表结构与当前是否一致。
      </div>
    </div>
  );
}
