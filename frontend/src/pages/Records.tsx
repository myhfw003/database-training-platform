import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { App, Button, Progress, Space, Table, Tag } from 'antd';
import { api, postJson, statusText } from '../api';
import PageHeader from '../components/PageHeader';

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

  const completed = rows.filter((r) => r.status === 'completed').length;
  const inProgress = rows.filter((r) => !TERMINAL.has(r.status)).length;
  const avg = rows.length > 0 ? Math.round(rows.reduce((s, r) => s + Number(r.completion), 0) / rows.length) : 0;

  return (
    <div>
      <PageHeader
        title="我的记录"
        subtitle="每一次实验尝试的完成度、用时与最终结果都会保存在这里。"
        extra={<Button onClick={() => navigate('/')}>返回场景广场</Button>}
      />

      <div className="stat-row" style={{ marginBottom: 16 }}>
        <div className="stat-tile">
          <div className="stat-label">全部尝试</div>
          <div className="stat-value">{rows.length}</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">已完成</div>
          <div className="stat-value primary">{completed}</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">进行中</div>
          <div className="stat-value">{inProgress}</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">平均完成度</div>
          <div className="stat-value">{avg}%</div>
        </div>
      </div>

      <section className="surface">
        <Table<RecordRow>
          loading={loading}
          rowKey="id"
          dataSource={rows}
          pagination={{ pageSize: 20, showSizeChanger: false }}
          locale={{ emptyText: '还没有实验记录，去场景广场挑一个开始吧' }}
          columns={[
            {
              title: '实验',
              render: (_, r) => (
                <a onClick={() => navigate(TERMINAL.has(r.status) ? `/workspace/${r.id}/record` : `/attempts/${r.id}`)}>
                  {r.task.title}
                </a>
              ),
            },
            { title: '场景', width: 110, render: (_, r) => <span className="muted">{r.scenario?.name ?? '—'}</span> },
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
              render: (_, r) => <Progress percent={Math.round(Number(r.completion))} size="small" strokeColor="#5CE1E6" />,
            },
            { title: '时长', width: 110, render: (_, r) => <span className="muted">{formatDuration(r)}</span> },
            {
              title: '创建时间',
              width: 180,
              render: (_, r) => <span className="muted">{new Date(r.createdAt).toLocaleString()}</span>,
            },
            {
              title: '操作',
              width: 190,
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
      </section>
    </div>
  );
}
