import { Button, Space, Typography } from 'antd';
import { useNavigate, useParams } from 'react-router-dom';
import { computeProgress, DEMO_LAB_ID, findLab, MODULES, type ProgressItem } from '../mocks/data';
import ScoreRing from '../components/diagrams/ScoreRing';

interface SavedRecord {
  attemptId: string;
  labId: string;
  title: string;
  scenario: string;
  completion: number;
  status: string;
  duration: string;
  at: string;
  items: ProgressItem[];
}

function fallbackRecord(attemptId: string): SavedRecord {
  const lab = findLab(DEMO_LAB_ID)!;
  const p = computeProgress({
    labId: DEMO_LAB_ID,
    hasBackup: true,
    restored: true,
    indexChecked: true,
    opCount: 3,
    hintUsed: {},
  });
  return {
    attemptId,
    labId: lab.id,
    title: lab.title,
    scenario: lab.scenario,
    completion: p.completion,
    status: '已完成',
    duration: '16 分 20 秒',
    at: '12-29 刚刚',
    items: p.items,
  };
}

function loadRecord(attemptId: string): SavedRecord {
  try {
    const raw = sessionStorage.getItem('dtp_record');
    if (raw) {
      const r = JSON.parse(raw) as SavedRecord;
      if (r.attemptId === attemptId) return r;
    }
  } catch {
    // ignore
  }
  return fallbackRecord(attemptId);
}

export default function Record() {
  const { attemptId } = useParams();
  const navigate = useNavigate();
  const rec = loadRecord(attemptId ?? '128');
  const mod = MODULES[(rec.scenario as keyof typeof MODULES) ?? 'backup'];
  const passedCount = rec.items.filter((i) => i.met).length;

  return (
    <div className="fade-up">
      <div className="panel" style={{ padding: '20px 22px', marginBottom: 16, display: 'flex', gap: 24, alignItems: 'center' }}>
        <div style={{ flex: 1 }}>
          <div className="dim" style={{ fontSize: 12.5 }}>
            attempt #{rec.attemptId} · {rec.at} · 用时 {rec.duration}
          </div>
          <Typography.Title level={3} style={{ margin: '6px 0 8px', fontSize: 21 }}>
            {rec.title} · 完成记录
          </Typography.Title>
          <Space size={8} wrap>
            <span className={`state-pill ${rec.completion >= 100 ? 'live' : 'busy'}`}>
              <i />
              {rec.status}
            </span>
            <span className="feature-chip">检查点 {passedCount}/{rec.items.length} 达成</span>
            <span className="feature-chip">{mod.label}</span>
            <span className="feature-chip">
              {rec.completion >= 100 ? '达到 100% 自动完成' : '按结束时完成度记录'}
            </span>
          </Space>
          <div className="muted" style={{ fontSize: 12.5, marginTop: 12, lineHeight: 1.75 }}>
            {rec.completion >= 100
              ? '全部检查点均已达成，结果已冻结；可以重来一次新的尝试，或回到场景广场挑下一个实验。'
              : '本次未达到 100%，检查点结果已冻结；可以重新开始一个新的尝试。'}
          </div>
        </div>
        <ScoreRing value={rec.completion} size={140} suffix="%" caption="最终完成度" />
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) 330px', gap: 16, alignItems: 'start' }}>
        <div className="panel">
          <div className="panel-head">
            <div className="panel-title">检查点判定过程</div>
            <span className="dim" style={{ fontSize: 12 }}>
              实时判定 · 终态后冻结
            </span>
          </div>
          <div className="panel-body" style={{ display: 'grid', gap: 0 }}>
            {rec.items.map((cp, i) => {
              const isLast = i === rec.items.length - 1;
              const tone = cp.met ? '#34d399' : '#fb7185';
              return (
                <div key={cp.id} style={{ display: 'flex', gap: 14 }}>
                  <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', width: 26, flexShrink: 0 }}>
                    <div
                      style={{
                        width: 24,
                        height: 24,
                        borderRadius: '50%',
                        display: 'grid',
                        placeItems: 'center',
                        border: `1px solid ${tone}`,
                        background: cp.met ? 'rgba(52,211,153,0.12)' : 'rgba(251,113,133,0.12)',
                        color: tone,
                        fontSize: 12,
                        fontWeight: 700,
                      }}
                    >
                      {cp.met ? '✓' : '✕'}
                    </div>
                    {!isLast && <div style={{ width: 1, flex: 1, minHeight: 34, background: 'linear-gradient(#22375b, #16253f)' }} />}
                  </div>
                  <div style={{ flex: 1, paddingBottom: isLast ? 0 : 18 }}>
                    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10 }}>
                      <div style={{ fontSize: 14, fontWeight: 600 }}>
                        {cp.title}
                        {cp.hintUsed && (
                          <span style={{ fontSize: 11.5, color: '#fcd34d', marginLeft: 8, fontWeight: 400 }}>
                            查看过提示 · 按 50% 权重计
                          </span>
                        )}
                      </div>
                      <div className="mono" style={{ fontSize: 12, color: cp.met ? '#6ee7b7' : '#fda4af' }}>
                        {cp.met ? `+${cp.contribution}%` : '0%'}
                      </div>
                    </div>
                    <div className="dim" style={{ fontSize: 12, marginTop: 6 }}>
                      权重 {Math.round(cp.weight * 100)}% · 状态：{cp.met ? '已达成' : '未达成'}
                    </div>
                  </div>
                </div>
              );
            })}
          </div>
        </div>

        <div style={{ display: 'grid', gap: 16 }}>
          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">完成度构成</div>
            </div>
            <div className="panel-body">
              {rec.items.map((cp) => (
                <div key={cp.id} style={{ marginBottom: 12 }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12.5, marginBottom: 5 }}>
                    <span className="muted">{cp.title}</span>
                    <span className="mono" style={{ color: cp.met ? '#6ee7b7' : '#8da2c0' }}>
                      {cp.contribution}
                    </span>
                  </div>
                  <div style={{ height: 7, background: '#16253f', borderRadius: 4, overflow: 'hidden' }}>
                    <div
                      style={{
                        width: `${cp.contribution}%`,
                        height: '100%',
                        background: 'linear-gradient(90deg, #4c8dff, #34d399)',
                        transition: 'width 0.6s ease',
                      }}
                    />
                  </div>
                </div>
              ))}
              <div className="dim" style={{ fontSize: 12, lineHeight: 1.75, marginTop: 6 }}>
                完成度 = Σ(权重 × 提示系数 × 是否达成) × 100；查看过提示的检查点提示系数为 0.5。
              </div>
            </div>
          </div>

          <Space>
            <Button onClick={() => navigate('/')}>场景广场</Button>
            <Button onClick={() => navigate('/me/records')}>我的记录</Button>
            <Button type="primary" onClick={() => navigate(`/labs/${rec.labId}`)}>
              再来一次
            </Button>
          </Space>
        </div>
      </div>
    </div>
  );
}
