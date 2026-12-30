import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { App, Button, Card, Progress, Space, Table, Tag, Typography } from 'antd';
import { api, postJson, statusText } from '../api';

type RecordRow = {
  id: number;
  status: string;
  completion: number;
  createdAt: string;
  startedAt: string | null;
  finishedAt: string | null;
  endReason: string | null;
  task: { slug: string; title: string };
  scenario: { slug: string; name: string } | null;
};

const TERMINAL = new Set(['completed', 'failed', 'expired', 'cancelled']);

function formatDuration(row: RecordRow): string {
  const start = row.startedAt ?? row.createdAt;
  if (!row.finishedAt) {
    return ['ready', 'active', 'queued', 'provisioning'].includes(row.status) ? '进行中' : '—';
  }
  const seconds = Math.max(0, Math.round((new Date(row.finishedAt).getTime() - new Date(start).getTime()) / 1000));
  if (seconds < 60) return `${seconds} 秒`;
  const minutes = Math.floor(seconds / 60);
  const rest = seconds % 60;
  if (minutes < 60) return `${minutes} 分 ${rest} 秒`;
  return `${Math.floor(minutes / 60)} 小时 ${minutes % 60} 分`;
}

export default function RecordsPage() {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [rows, setRows] = useState<RecordRow[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    (async () => {
      try {
        setRows(await api<RecordRow[]>('/api/v1/attempts?limit=200'));
      } catch (e) {
        message.error(e instanceof Error ? e.message : '记录加载失败');
      } finally {
        setLoading(false);
      }
    })();
  }, [message]);

  const restart = async (taskSlug: string) => {
    try {
      const resp = await postJson<{ attemptId: number }>('/api/v1/attempts', { taskSlug });
      navigate(`/attempts/${resp.attemptId}`);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '重新开始失败');
    }
  };

  return (
    <Card title="我的记录" extra={<Button onClick={() => navigate('/')}>返回场景首页</Button>}>
      <Table<RecordRow>
        loading={loading}
        rowKey="id"
        dataSource={rows}
        pagination={{ pageSize: 20, showSizeChanger: false }}
        locale={{ emptyText: '还没有实验记录，去场景首页挑一个开始吧' }}
        columns={[
          {
            title: '实验',
            render: (_, r) => (
              <Typography.Link onClick={() => navigate(TERMINAL.has(r.status) ? `/workspace/${r.id}/record` : `/attempts/${r.id}`)}>
                {r.task.title}
              </Typography.Link>
            ),
          },
          { title: '场景', width: 120, render: (_, r) => r.scenario?.name ?? '—' },
          {
            title: '状态',
            width: 110,
            render: (_, r) => (
              <Tag color={r.status === 'completed' ? 'success' : r.status === 'active' || r.status === 'ready' ? 'processing' : 'default'}>
                {statusText[r.status] ?? r.status}
              </Tag>
            ),
          },
          {
            title: '完成度',
            width: 150,
            render: (_, r) => <Progress percent={Math.round(Number(r.completion))} size="small" />,
          },
          { title: '时长', width: 110, render: (_, r) => formatDuration(r) },
          {
            title: '创建时间',
            width: 190,
            render: (_, r) => new Date(r.createdAt).toLocaleString(),
          },
          {
            title: '操作',
            width: 210,
            render: (_, r) => (
              <Space>
                {TERMINAL.has(r.status) ? (
                  <>
                    <Button size="small" onClick={() => navigate(`/workspace/${r.id}/record`)}>
                      查看记录
                    </Button>
                    <Button size="small" type="primary" onClick={() => void restart(r.task.slug)}>
                      重来
                    </Button>
                  </>
                ) : (
                  <Button size="small" type="primary" onClick={() => navigate(`/attempts/${r.id}`)}>
                    继续实验
                  </Button>
                )}
              </Space>
            ),
          },
        ]}
      />
    </Card>
  );
}
