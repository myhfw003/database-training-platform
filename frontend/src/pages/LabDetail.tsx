import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { App, Button, Spin, Tag } from 'antd';
import { ClockCircleOutlined, DatabaseOutlined, NodeIndexOutlined, PlayCircleOutlined, QuestionCircleOutlined } from '@ant-design/icons';
import { api, difficultyText, engineText, postJson, type TaskDetail } from '../api';
import PageHeader from '../components/PageHeader';

const TOPOLOGY_LABEL: Record<string, string> = {
  single: '单节点',
  migration: '迁移',
  'mysql-replication': 'MySQL 主从复制',
  'pg-replication': 'PostgreSQL 主从复制',
};

export default function LabDetailPage() {
  const { slug } = useParams<{ slug: string }>();
  const navigate = useNavigate();
  const { message } = App.useApp();
  const [detail, setDetail] = useState<TaskDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [starting, setStarting] = useState(false);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const data = await api<TaskDetail>(`/api/v1/tasks/${encodeURIComponent(slug ?? '')}`);
        if (!cancelled) setDetail(data);
      } catch (e) {
        if (!cancelled) message.error(e instanceof Error ? e.message : '加载失败');
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [slug, message]);

  const start = async () => {
    setStarting(true);
    try {
      const resp = await postJson<{ attemptId: number }>('/api/v1/attempts', { taskSlug: detail?.slug });
      navigate(`/attempts/${resp.attemptId}`);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '开始实验失败');
    } finally {
      setStarting(false);
    }
  };

  if (loading) {
    return (
      <div style={{ display: 'grid', placeItems: 'center', minHeight: 320 }}>
        <Spin />
      </div>
    );
  }
  if (!detail) {
    return <div className="surface empty-hint">实验不存在或尚未发布。</div>;
  }

  const totalWeight = detail.checkpoints.reduce((sum, c) => sum + c.weight, 0);

  return (
    <div>
      <PageHeader
        title={detail.title}
        subtitle={
          <span style={{ display: 'inline-flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
            <Tag style={{ marginInlineEnd: 0 }}>{detail.scenario.name}</Tag>
            <Tag color="cyan" style={{ marginInlineEnd: 0 }}>
              {difficultyText(detail.difficulty)}
            </Tag>
            {detail.tags.map((t) => (
              <span key={t} style={{ fontSize: 12, color: 'var(--text-3)' }}>
                #{t}
              </span>
            ))}
          </span>
        }
        extra={<Button onClick={() => navigate('/')}>返回场景广场</Button>}
      />

      <div className="detail-grid">
        <div style={{ display: 'grid', gap: 18 }}>
          <section className="surface">
            <div className="surface-head">
              <h2 className="surface-title">实验说明</h2>
            </div>
            <div className="surface-body">
              <p style={{ margin: 0, color: 'var(--text-2)', fontSize: 13.5, lineHeight: 1.8 }}>{detail.summary}</p>
              {detail.knowledgePoints.length > 0 && (
                <div style={{ marginTop: 16 }}>
                  <div className="muted" style={{ fontSize: 12, marginBottom: 8 }}>
                    涉及知识点
                  </div>
                  <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                    {detail.knowledgePoints.map((k) => (
                      <span key={k} className="pill">
                        {k}
                      </span>
                    ))}
                  </div>
                </div>
              )}
            </div>
          </section>

          <section className="surface">
            <div className="surface-head">
              <h2 className="surface-title">
                检查点与权重 <span className="section-count">{detail.checkpoints.length} 项</span>
              </h2>
            </div>
            <div className="surface-body" style={{ paddingTop: 6, paddingBottom: 10 }}>
              {detail.checkpoints.length === 0 ? (
                <div className="empty-hint">该实验暂未声明检查点</div>
              ) : (
                detail.checkpoints.map((c, idx) => (
                  <div className="checkpoint-row" key={c.id}>
                    <span className="checkpoint-idx">{String(idx + 1).padStart(2, '0')}</span>
                    <span style={{ flex: 1, fontSize: 13.5 }}>{c.title}</span>
                    {c.hasHint && (
                      <span className="pill">
                        <QuestionCircleOutlined /> 提供提示
                      </span>
                    )}
                    <span className="pill primary" style={{ minWidth: 46, justifyContent: 'center' }}>
                      {totalWeight > 0 ? `${Math.round((c.weight / totalWeight) * 100)}%` : '—'}
                    </span>
                  </div>
                ))
              )}
              <p className="muted" style={{ margin: '10px 0 0', fontSize: 12, lineHeight: 1.6 }}>
                完成度 = 100 × Σ(权重 × 提示系数 × 是否达成) / 总权重；查看提示后该检查点的提示系数降为 0.5，且不可撤销。
              </p>
            </div>
          </section>
        </div>

        <aside className="side-sticky">
          <section className="surface">
            <div className="surface-body">
              <div className="meta-list">
                <div className="meta-row">
                  <span className="k">
                    <DatabaseOutlined /> 数据库引擎
                  </span>
                  <span className="v">{engineText(detail.dbEngine)}</span>
                </div>
                <div className="meta-row">
                  <span className="k">
                    <NodeIndexOutlined /> 拓扑
                  </span>
                  <span className="v">{TOPOLOGY_LABEL[detail.topology] ?? detail.topology}</span>
                </div>
                <div className="meta-row">
                  <span className="k">
                    <ClockCircleOutlined /> 预计用时
                  </span>
                  <span className="v">{detail.estimatedMinutes} 分钟</span>
                </div>
                <div className="meta-row">
                  <span className="k">我的状态</span>
                  <span className="v">
                    {detail.my.state === 'completed'
                      ? '已完成 100%'
                      : detail.my.state === 'in_progress'
                        ? `进行中 ${detail.my.completion}%`
                        : '未开始'}
                  </span>
                </div>
              </div>
              <Button
                type="primary"
                size="large"
                block
                icon={<PlayCircleOutlined />}
                loading={starting}
                onClick={start}
                style={{ marginTop: 20 }}
              >
                {detail.my.state === 'in_progress' ? '开始新的尝试' : '开始实验'}
              </Button>
              <p className="muted" style={{ margin: '12px 0 0', fontSize: 12, lineHeight: 1.6 }}>
                开始后将为您创建独立的沙箱环境，整个过程约需 10–60 秒。
              </p>
            </div>
          </section>
        </aside>
      </div>
    </div>
  );
}
