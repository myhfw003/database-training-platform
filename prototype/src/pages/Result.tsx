import { useState } from 'react';
import { Button, Modal, Space, Typography } from 'antd';
import { useNavigate, useParams } from 'react-router-dom';
import { resultCheckpoints, type ResultCheckpoint } from '../mocks/data';
import ScoreRing from '../components/diagrams/ScoreRing';

const passScore = Math.round(
  resultCheckpoints.reduce((s, c) => s + (c.passed ? c.weight * 100 : 0), 0)
);

function ValidatorChip({ value }: { value: string }) {
  return (
    <span
      className="mono"
      style={{
        fontSize: 11,
        padding: '2px 7px',
        borderRadius: 6,
        color: '#9fc2ff',
        background: 'rgba(76,141,255,0.12)',
        border: '1px solid rgba(76,141,255,0.35)',
      }}
    >
      {value}
    </span>
  );
}

export default function Result() {
  const navigate = useNavigate();
  const { attemptId } = useParams();
  const [hintModal, setHintModal] = useState<ResultCheckpoint | null>(null);
  const passedCount = resultCheckpoints.filter((c) => c.passed).length;
  const failed = resultCheckpoints.filter((c) => !c.passed);

  return (
    <div className="fade-up">
      <div className="panel" style={{ padding: '20px 22px', marginBottom: 16, display: 'flex', gap: 24, alignItems: 'center' }}>
        <div style={{ flex: 1 }}>
          <div className="dim" style={{ fontSize: 12.5 }}>
            attempt #{attemptId} · 提交于 12-29 10:21
          </div>
          <Typography.Title level={3} style={{ margin: '6px 0 8px', fontSize: 21 }}>
            误删订单后的恢复 · 评分结果
          </Typography.Title>
          <Space size={8} wrap>
            <span className="state-pill live">
              <i />
              任务已完成
            </span>
            <span className="feature-chip">检查点 {passedCount}/{resultCheckpoints.length} 通过</span>
            <span className="feature-chip">未使用提示</span>
            <span className="feature-chip">评分耗时 12.4 秒</span>
          </Space>
          <div className="muted" style={{ fontSize: 12.5, marginTop: 12, lineHeight: 1.75 }}>
            没有 required 项失败，本任务判定为通过。未通过的检查点仍可重来一次新的尝试。
          </div>
        </div>
        <ScoreRing value={passScore} size={140} caption="最终得分" />
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) 330px', gap: 16, alignItems: 'start' }}>
        <div className="panel">
          <div className="panel-head">
            <div className="panel-title">评分过程</div>
            <span className="dim" style={{ fontSize: 12 }}>
              按检查点顺序执行，只读校验
            </span>
          </div>
          <div className="panel-body" style={{ display: 'grid', gap: 0 }}>
            {resultCheckpoints.map((cp, i) => {
              const isLast = i === resultCheckpoints.length - 1;
              const tone = cp.passed ? '#34d399' : '#fb7185';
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
                        background: cp.passed ? 'rgba(52,211,153,0.12)' : 'rgba(251,113,133,0.12)',
                        color: tone,
                        fontSize: 12,
                        fontWeight: 700,
                      }}
                    >
                      {cp.passed ? '✓' : '✕'}
                    </div>
                    {!isLast && <div style={{ width: 1, flex: 1, minHeight: 34, background: 'linear-gradient(#22375b, #16253f)' }} />}
                  </div>
                  <div style={{ flex: 1, paddingBottom: isLast ? 0 : 18 }}>
                    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10 }}>
                      <div style={{ fontSize: 14, fontWeight: 600 }}>{cp.title}</div>
                      <div className="mono" style={{ fontSize: 12, color: cp.passed ? '#6ee7b7' : '#fda4af' }}>
                        {cp.passed ? '+' : '0'} {Math.round(cp.weight * 100)} 分
                      </div>
                    </div>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 6, flexWrap: 'wrap' }}>
                      <ValidatorChip value={cp.validator} />
                      <span className="mono" style={{ fontSize: 11.5, color: '#7d94b8' }}>
                        {cp.target}
                      </span>
                      <span className="dim" style={{ fontSize: 11.5 }}>
                        权重 {cp.weight}
                      </span>
                    </div>
                    {!cp.passed && (
                      <div style={{ marginTop: 10 }}>
                        <Button size="small" danger onClick={() => setHintModal(cp)}>
                          查看提示
                        </Button>
                      </div>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        </div>

        <div style={{ display: 'grid', gap: 16 }}>
          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">得分构成</div>
            </div>
            <div className="panel-body">
              {resultCheckpoints.map((cp) => (
                <div key={cp.id} style={{ marginBottom: 12 }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12.5, marginBottom: 5 }}>
                    <span className="muted">{cp.title}</span>
                    <span className="mono" style={{ color: cp.passed ? '#6ee7b7' : '#8da2c0' }}>
                      {cp.passed ? Math.round(cp.weight * 100) : 0}
                    </span>
                  </div>
                  <div style={{ height: 7, background: '#16253f', borderRadius: 4, overflow: 'hidden' }}>
                    <div
                      style={{
                        width: `${cp.passed ? cp.weight * 100 : 0}%`,
                        height: '100%',
                        background: 'linear-gradient(90deg, #4c8dff, #34d399)',
                        transition: 'width 0.6s ease',
                      }}
                    />
                  </div>
                </div>
              ))}
              <div className="dim" style={{ fontSize: 12, lineHeight: 1.75, marginTop: 6 }}>
                总分按权重加权求和；查看提示的检查点按 50% 计。本次未使用提示。
              </div>
            </div>
          </div>

          {failed.length > 0 && (
            <div className="panel" style={{ borderColor: 'rgba(251,113,133,0.35)' }}>
              <div className="panel-head">
                <div className="panel-title" style={{ color: '#fda4af' }}>
                  下一步建议
                </div>
              </div>
              <div className="panel-body">
                <div style={{ fontSize: 13, lineHeight: 1.8, color: '#d9c2c8' }}>
                  「{failed[0].title}」未通过。先看提示，再重来一次：在还原前确认原表的索引定义，
                  还原后执行 <span className="mono" style={{ color: '#9fc2ff' }}>SHOW INDEX FROM invoices</span> 检查。
                </div>
              </div>
            </div>
          )}

          <Space>
            <Button onClick={() => navigate('/courses')}>返回任务列表</Button>
            <Button type="primary" onClick={() => navigate('/tasks/t2')}>
              重来
            </Button>
          </Space>
        </div>
      </div>

      <Modal
        open={hintModal !== null}
        title={`提示 · ${hintModal?.title ?? ''}`}
        onCancel={() => setHintModal(null)}
        footer={<Button onClick={() => setHintModal(null)}>知道了</Button>}
      >
        <Typography.Paragraph style={{ lineHeight: 1.85 }}>{hintModal?.hint}</Typography.Paragraph>
      </Modal>
    </div>
  );
}
