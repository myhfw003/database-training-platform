import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { App, Button, Card, Descriptions, List, Space, Spin, Tag, Typography } from 'antd';
import { api, difficultyText, postJson, type TaskDetail } from '../api';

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
    return <Typography.Paragraph type="secondary">实验不存在或尚未发布。</Typography.Paragraph>;
  }

  const totalWeight = detail.checkpoints.reduce((sum, c) => sum + c.weight, 0);

  return (
    <Space direction="vertical" size={16} style={{ width: '100%', maxWidth: 960 }}>
      <Card
        title={
          <Space>
            <span>{detail.title}</span>
            <Tag>{detail.scenario.name}</Tag>
            <Tag color="blue">{difficultyText(detail.difficulty)}</Tag>
          </Space>
        }
        extra={
          <Button type="primary" loading={starting} onClick={start}>
            {detail.my.state === 'in_progress' ? '继续安排新一次尝试' : '开始实验'}
          </Button>
        }
      >
        <Typography.Paragraph>{detail.summary}</Typography.Paragraph>
        <Descriptions size="small" column={2}>
          <Descriptions.Item label="数据库引擎">{detail.dbEngine === 'both' ? 'MySQL / PostgreSQL' : detail.dbEngine}</Descriptions.Item>
          <Descriptions.Item label="拓扑">{detail.topology}</Descriptions.Item>
          <Descriptions.Item label="预计用时">{detail.estimatedMinutes} 分钟</Descriptions.Item>
          <Descriptions.Item label="我的状态">
            {detail.my.state === 'completed' ? '已完成 100%' : detail.my.state === 'in_progress' ? `进行中 ${detail.my.completion}%` : '未开始'}
          </Descriptions.Item>
        </Descriptions>
        <Space wrap style={{ marginTop: 8 }}>
          {detail.tags.map((t) => (
            <Tag key={t}>{t}</Tag>
          ))}
        </Space>
      </Card>

      <Card title="检查点与权重" size="small">
        <List
          dataSource={detail.checkpoints}
          locale={{ emptyText: '该实验暂未声明检查点' }}
          renderItem={(c) => (
            <List.Item
              extra={
                <Tag color="blue">{totalWeight > 0 ? `${Math.round((c.weight / totalWeight) * 100)}%` : '—'}</Tag>
              }
            >
              <Space>
                <Typography.Text>{c.title}</Typography.Text>
                {c.hasHint && <Tag>提供提示</Tag>}
              </Space>
            </List.Item>
          )}
        />
        <Typography.Paragraph type="secondary" style={{ marginBottom: 0, marginTop: 8, fontSize: 12 }}>
          完成度 = 100 × Σ(权重 × 提示系数 × 是否达成) / 总权重；查看提示后该检查点的提示系数降为 0.5，且不可撤销。
        </Typography.Paragraph>
      </Card>
    </Space>
  );
}
