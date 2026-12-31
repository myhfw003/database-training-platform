import { Typography } from 'antd';

export default function CompletionRing({
  percent,
  size = 96,
  completed = false,
  dropped = false,
}: {
  percent: number;
  size?: number;
  completed?: boolean;
  dropped?: boolean;
}) {
  const value = Math.max(0, Math.min(100, Number.isFinite(percent) ? percent : 0));
  const stroke = 8;
  const radius = (size - stroke) / 2;
  const circumference = 2 * Math.PI * radius;
  const offset = circumference * (1 - value / 100);
  const color = completed ? '#52c41a' : dropped ? '#faad14' : value >= 100 ? '#52c41a' : '#5CE1E6';
  return (
    <div style={{ display: 'inline-flex', alignItems: 'center', gap: 12 }}>
      <div style={{ position: 'relative', width: size, height: size }} aria-label={`完成度 ${value}%`}>
        <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} style={{ transform: 'rotate(-90deg)' }}>
          <circle cx={size / 2} cy={size / 2} r={radius} fill="none" stroke="rgba(255,255,255,0.12)" strokeWidth={stroke} />
          <circle
            cx={size / 2}
            cy={size / 2}
            r={radius}
            fill="none"
            stroke={color}
            strokeWidth={stroke}
            strokeLinecap="round"
            strokeDasharray={circumference}
            strokeDashoffset={offset}
            style={{ transition: 'stroke-dashoffset 0.6s ease, stroke 0.3s ease' }}
          />
        </svg>
        <div style={{ position: 'absolute', inset: 0, display: 'grid', placeItems: 'center' }}>
          <Typography.Text strong style={{ fontSize: size / 4, color }}>
            {Math.round(value)}%
          </Typography.Text>
        </div>
      </div>
      <div>
        <Typography.Text type="secondary">完成度</Typography.Text>
        <div>
          <Typography.Text strong style={{ color }}>
            {completed ? '已完成' : dropped ? '完成度下降' : value >= 100 ? '已完成' : '进行中'}
          </Typography.Text>
        </div>
      </div>
    </div>
  );
}
