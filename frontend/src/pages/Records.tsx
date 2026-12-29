import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { App, Card, Progress, Table, Tag } from 'antd';
import { api, statusText } from '../api';

type RecordRow = {
  id: number;
  status: string;
  completion: number;
  createdAt: string;
  finishedAt: string | null;
  endReason: string | null;
  task: { slug: string; title: string };
  scenario: { slug: string; name: string };
};

export default function RecordsPage() {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [rows, setRows] = useState<RecordRow[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const data = await api<RecordRow[]>('/api/v1/attempts?limit=100');
        if (!cancelled) setRows(data);
      } catch (e) {
        if (!cancelled) message.error(e instanceof Error ? e.message : '加载失败');
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [message]);

  return (
    <Card title="我的实验记录">
      <Table<RecordRow>
        rowKey="id"
        loading={loading}
        dataSource={rows}
        pagination={{ pageSize: 20 }}
        onRow={(row) => ({ onClick: () => navigate(`/attempts/${row.id}`), style: { cursor: 'pointer' } })}
        columns={[
          { title: '编号', dataIndex: 'id', width: 80 },
          { title: '实验', render: (_, r) => r.task.title },
          { title: '场景', width: 140, render: (_, r) => <Tag>{r.scenario.name}</Tag> },
          {
            title: '状态',
            width: 120,
            render: (_, r) => <Tag color={r.status === 'completed' ? 'success' : r.status === 'active' || r.status === 'ready' ? 'processing' : 'default'}>{statusText[r.status] ?? r.status}</Tag>,
          },
          { title: '完成度', width: 180, render: (_, r) => <Progress percent={Number(r.completion)} size="small" /> },
          { title: '创建时间', width: 190, render: (_, r) => new Date(r.createdAt).toLocaleString() },
        ]}
      />
    </Card>
  );
}
