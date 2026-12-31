import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { Alert, App, Button, Space, Spin, Tag } from 'antd';
import { api, engineText, postJson, statusText, type AttemptInfo, type ProgressInfo, type ReviewResponse } from '../api';
import { useAuth } from '../App';
import CompletionRing from '../components/CompletionRing';
import PageHeader from '../components/PageHeader';

const TERMINAL = new Set(['completed', 'failed', 'expired', 'cancelled']);
const END_REASON_TEXT: Record<string, string> = {
  completed_100: '完成度达到 100% 自动完成',
  user_end: '用户结束实验',
  expired: '超过 10 分钟时限',
  host_reboot: '宿主机重启',
  worker_restarted: 'Worker 重启且无法恢复',
  failed: '环境准备失败',
  cancelled: '已取消',
};

function formatDuration(start: string | null, end: string | null): string {
  if (!start || !end) return '—';
  const seconds = Math.max(0, Math.round((new Date(end).getTime() - new Date(start).getTime()) / 1000));
  if (seconds < 60) return `${seconds} 秒`;
  const minutes = Math.floor(seconds / 60);
  return minutes < 60 ? `${minutes} 分 ${seconds % 60} 秒` : `${Math.floor(minutes / 60)} 小时 ${minutes % 60} 分`;
}

export default function RecordPage() {
  const { attemptId } = useParams<{ attemptId: string }>();
  const id = Number(attemptId);
  const { message } = App.useApp();
  const { features } = useAuth();
  const navigate = useNavigate();
  const [attempt, setAttempt] = useState<AttemptInfo | null>(null);
  const [progress, setProgress] = useState<ProgressInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const [restarting, setRestarting] = useState(false);
  const [review, setReview] = useState<ReviewResponse | null>(null);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const [a, p] = await Promise.all([
          api<AttemptInfo>(`/api/v1/attempts/${id}`),
          api<ProgressInfo>(`/api/v1/attempts/${id}/progress`),
        ]);
        if (cancelled) return;
        setAttempt(a);
        setProgress(p);
      } catch (e) {
        if (!cancelled) message.error(e instanceof Error ? e.message : '完成记录加载失败');
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [id, message]);

  useEffect(() => {
    if (!features.reviewEnabled) return;
    if (!attempt || !TERMINAL.has(attempt.status)) return;
    let cancelled = false;
    api<ReviewResponse>(`/api/v1/attempts/${id}/review`)
      .then((r) => {
        if (!cancelled) setReview(r);
      })
      .catch(() => {
        if (!cancelled) setReview(null);
      });
    return () => {
      cancelled = true;
    };
  }, [attempt, features.reviewEnabled, id]);

  const restart = async () => {
    if (!attempt?.task) return;
    setRestarting(true);
    try {
      const resp = await postJson<{ attemptId: number }>('/api/v1/attempts', { taskSlug: attempt.task.slug });
      navigate(`/attempts/${resp.attemptId}`);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '重新开始失败');
      setRestarting(false);
    }
  };

  if (loading) {
    return (
      <div style={{ display: 'grid', placeItems: 'center', minHeight: 240 }}>
        <Spin />
      </div>
    );
  }
  if (!attempt) {
    return <Alert type="warning" showIcon message="完成记录不存在或无权访问" />;
  }

  const completion = Number(progress?.completion ?? attempt.completion);
  const terminal = TERMINAL.has(attempt.status);
  const checkpoints = progress?.checkpoints ?? [];
  const metCount = checkpoints.filter((cp) => cp.status === 'met').length;

  return (
    <div>
      <PageHeader
        title={attempt.task?.title ?? `尝试 #${attempt.id}`}
        subtitle={
          <span style={{ display: 'inline-flex', gap: 8, alignItems: 'center' }}>
            <Tag style={{ marginInlineEnd: 0 }}>{attempt.task?.scenario?.name ?? '—'}</Tag>
            <Tag color={attempt.status === 'completed' ? 'success' : 'default'} style={{ marginInlineEnd: 0 }}>
              {statusText[attempt.status] ?? attempt.status}
            </Tag>
          </span>
        }
        extra={
          <Space>
            <Button onClick={() => navigate('/records')}>我的记录</Button>
            {!terminal && <Button onClick={() => navigate(`/attempts/${attempt.id}`)}>继续实验</Button>}
            <Button type="primary" loading={restarting} disabled={!attempt.task} onClick={() => void restart()}>
              重来
            </Button>
          </Space>
        }
      />

      {!terminal && (
        <Alert
          style={{ marginBottom: 16 }}
          type="info"
          showIcon
          message="该尝试尚未结束，完成记录会在结束后冻结"
        />
      )}

      <div className="page-grid-2">
        <aside className="side-sticky">
          <section className="surface">
            <div className="surface-body">
              <CompletionRing percent={completion} size={112} completed={attempt.status === 'completed'} />
              <div className="meta-list" style={{ marginTop: 20 }}>
                <div className="meta-row">
                  <span className="k">数据库引擎</span>
                  <span className="v">{engineText(attempt.task?.dbEngine ?? '')}</span>
                </div>
                <div className="meta-row">
                  <span className="k">拓扑</span>
                  <span className="v">{attempt.task?.topology}</span>
                </div>
                <div className="meta-row">
                  <span className="k">开始时间</span>
                  <span className="v">{attempt.startedAt ? new Date(attempt.startedAt).toLocaleString() : '—'}</span>
                </div>
                <div className="meta-row">
                  <span className="k">结束时间</span>
                  <span className="v">{attempt.finishedAt ? new Date(attempt.finishedAt).toLocaleString() : '—'}</span>
                </div>
                <div className="meta-row">
                  <span className="k">用时</span>
                  <span className="v">{formatDuration(attempt.startedAt, attempt.finishedAt)}</span>
                </div>
                <div className="meta-row">
                  <span className="k">结束原因</span>
                  <span className="v" style={{ textAlign: 'right' }}>
                    {attempt.endReason ? END_REASON_TEXT[attempt.endReason] ?? attempt.endReason : '—'}
                  </span>
                </div>
              </div>
            </div>
          </section>
        </aside>

        <div style={{ display: 'grid', gap: 18 }}>
          <section className="surface">
            <div className="surface-head">
              <h2 className="surface-title">
                检查点明细 <span className="section-count">{metCount} / {checkpoints.length} 已达成</span>
              </h2>
            </div>
            <div className="surface-body">
              {checkpoints.length === 0 ? (
                <div className="empty-hint">暂无检查点数据</div>
              ) : (
                checkpoints.map((cp, idx) => (
                  <div className="checkpoint-row" key={cp.id}>
                    <span className="checkpoint-idx">{String(idx + 1).padStart(2, '0')}</span>
                    <div style={{ flex: 1, minWidth: 0 }}>
                      <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                        <span style={{ fontSize: 13.5, fontWeight: 500 }}>{cp.title}</span>
                        {cp.hintUsed && <span className="pill warning">已用提示（系数 {progress?.hintPenalty ?? 0.5}）</span>}
                      </div>
                      {review?.checkpoints.find((rc) => rc.id === cp.id)?.guide?.how && (
                        <div style={{ fontSize: 12.5, color: 'var(--text-2)', marginTop: 4, lineHeight: 1.6 }}>
                          {review.checkpoints.find((rc) => rc.id === cp.id)!.guide!.how}
                        </div>
                      )}
                      <div className="muted" style={{ fontSize: 12, marginTop: 3 }}>
                        权重 {cp.weight} · 贡献 {Number(cp.contribution).toFixed(1)} 分
                      </div>
                    </div>
                    <Tag
                      color={cp.status === 'met' ? 'success' : cp.status === 'error' ? 'warning' : 'default'}
                      style={{ marginInlineEnd: 0 }}
                    >
                      {cp.status === 'met' ? '已达成' : cp.status === 'error' ? '判定异常' : '未达成'}
                    </Tag>
                  </div>
                ))
              )}
            </div>
          </section>

          {review && (review.review || review.guide.prerequisites.length > 0 || review.guide.goals.length > 0 || review.knowledgePoints.length > 0) && (
            <section className="surface">
              <div className="surface-head">
                <h2 className="surface-title">复盘</h2>
                {review.review?.reference && <span className="pill primary">含参考答案要点</span>}
              </div>
              <div className="surface-body" style={{ display: 'grid', gap: 16 }}>
                {(review.guide.prerequisites.length > 0 || review.guide.goals.length > 0) && (
                  <div className="guide-meta-grid">
                    {review.guide.prerequisites.length > 0 && (
                      <div>
                        <div className="guide-meta-label">前置知识点</div>
                        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                          {review.guide.prerequisites.map((p) => (
                            <span className="pill" key={p}>{p}</span>
                          ))}
                        </div>
                      </div>
                    )}
                    {review.guide.goals.length > 0 && (
                      <div>
                        <div className="guide-meta-label">学习目标</div>
                        <ul className="guide-goals">
                          {review.guide.goals.map((g) => (
                            <li key={g}>{g}</li>
                          ))}
                        </ul>
                      </div>
                    )}
                  </div>
                )}
                {review.knowledgePoints.length > 0 && (
                  <div>
                    <div className="guide-meta-label">知识点</div>
                    <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                      {review.knowledgePoints.map((k) => (
                        <span className="pill" key={k}>{k}</span>
                      ))}
                    </div>
                  </div>
                )}
                {review.review?.summary && (
                  <div>
                    <div className="guide-meta-label">知识点小结</div>
                    <div style={{ fontSize: 13, color: 'var(--text)', lineHeight: 1.8 }}>{review.review.summary}</div>
                  </div>
                )}
                {review.review?.reference && (
                  <div>
                    <div className="guide-meta-label">参考答案要点</div>
                    <pre className="terminal" style={{ margin: 0, whiteSpace: 'pre-wrap' }}>{review.review.reference}</pre>
                  </div>
                )}
                {review.review && review.review.pitfalls.length > 0 && (
                  <div>
                    <div className="guide-meta-label">常见踩坑</div>
                    <ul className="guide-goals" style={{ color: 'var(--text-2)' }}>
                      {review.review.pitfalls.map((p) => (
                        <li key={p}>{p}</li>
                      ))}
                    </ul>
                  </div>
                )}
              </div>
            </section>
          )}

          {attempt.status === 'completed' && (
            <section className="surface">
              <div className="surface-body" style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, flexWrap: 'wrap' }}>
                <Space>
                  <Tag color="success" style={{ marginInlineEnd: 0 }}>
                    实验已完成 100%
                  </Tag>
                  <span className="muted" style={{ fontSize: 13 }}>
                    可以再来一次巩固操作，或换一个实验继续练习。
                  </span>
                </Space>
                <Button type="primary" loading={restarting} onClick={() => void restart()}>
                  再来一次
                </Button>
              </div>
            </section>
          )}
        </div>
      </div>
    </div>
  );
}
