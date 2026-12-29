import { useId } from 'react';

export default function ScoreRing({
  value,
  size = 132,
  stroke = 10,
  suffix = '分',
  tone = 'auto',
  caption = '总分',
}: {
  value: number;
  size?: number;
  stroke?: number;
  suffix?: string;
  tone?: 'auto' | 'amber' | 'green';
  caption?: string;
}) {
  const gid = useId().replace(/:/g, '');
  const r = (size - stroke) / 2;
  const c = 2 * Math.PI * r;
  const clamped = Math.max(0, Math.min(100, value));
  const offset = c * (1 - clamped / 100);
  const color =
    tone === 'green' ? '#34d399' : tone === 'amber' ? '#fbbf24' : clamped >= 60 ? '#34d399' : '#fbbf24';
  return (
    <div style={{ position: 'relative', width: size, height: size, flexShrink: 0 }}>
      <svg width={size} height={size}>
        <defs>
          <linearGradient id={gid} x1="0" y1="0" x2="1" y2="1">
            <stop offset="0%" stopColor={color} />
            <stop offset="100%" stopColor="#4c8dff" />
          </linearGradient>
        </defs>
        <circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke="#16253f" strokeWidth={stroke} />
        <circle
          cx={size / 2}
          cy={size / 2}
          r={r}
          fill="none"
          stroke={`url(#${gid})`}
          strokeWidth={stroke}
          strokeLinecap="round"
          strokeDasharray={c}
          strokeDashoffset={offset}
          transform={`rotate(-90 ${size / 2} ${size / 2})`}
          style={{ transition: 'stroke-dashoffset 0.8s ease' }}
        />
      </svg>
      <div
        style={{
          position: 'absolute',
          inset: 0,
          display: 'flex',
          flexDirection: 'column',
          alignItems: 'center',
          justifyContent: 'center',
          lineHeight: 1.1,
        }}
      >
        <span style={{ fontSize: size * 0.28, fontWeight: 700, fontVariantNumeric: 'tabular-nums' }}>
          {value}
          <span style={{ fontSize: size * 0.13, fontWeight: 500, color: 'var(--muted)', marginLeft: 2 }}>{suffix}</span>
        </span>
        <span style={{ fontSize: 11, color: 'var(--dim)', marginTop: 4 }}>{caption}</span>
      </div>
    </div>
  );
}
