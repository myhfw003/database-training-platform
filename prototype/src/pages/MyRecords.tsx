import { Button, Space, Table, Tag } from 'antd';
import { useNavigate } from 'react-router-dom';
import { getCheckpoints, MODULES, myRecords, type ModuleKind, type RecordRow } from '../mocks/data';
import { PageTitle } from '../components/Layout';

interface ViewRow extends RecordRow {
  fromSession?: boolean;
}

function loadSessionRecord(): ViewRow | null {
  try {
    const raw = sessionStorage.getItem('dtp_record');
    if (!raw) return null;
    const r = JSON.parse(raw);
    return {
      id: r.attemptId,
      labId: r.labId,
      title: r.title,
      scenario: r.scenario,
      completion: r.completion,
      status: r.status,
      duration: r.duration,
      at: r.at,
      fromSession: true,
    } as ViewRow;
  } catch {
    return null;
  }
}

function buildRecordFor(row: ViewRow) {
  const cps = getCheckpoints(row.labId);
  const W = cps.reduce((s, c) => s + c.weight, 0);
  let acc = 0;
  const items = cps.map((c) => {
    acc += (100 * c.weight) / W;
    const met = row.completion >= acc - 0.01;
    return { ...c, met, hintUsed: false, contribution: met ? Math.round((100 * c.weight) / W * 10) / 10 : 0 };
  });
  return {
    attemptId: row.id,
    labId: row.labId,
    title: row.title,
    scenario: row.scenario,
    completion: row.completion,
    status: row.status,
    duration: row.duration,
    at: row.at,
    items,
  };
}

export default function MyRecords() {
  const navigate = useNavigate();
  const session = loadSessionRecord();
  const rows: ViewRow[] = session ? [session, ...myRecords] : myRecords;

  const view = (row: ViewRow) => {
    if (!row.fromSession) {
      sessionStorage.setItem('dtp_record', JSON.stringify(buildRecordFor(row)));
    }
    navigate(`/workspace/${row.id}/record`);
  };

  return (
    <div className="fade-up">
      <PageTitle title="我的记录" sub="每次尝试都会保留：完成度在操作过程中实时生成，结束时冻结。" />
      <div className="panel">
        <Table<ViewRow>
          rowKey={(r) => r.id}
          dataSource={rows}
          pagination={false}
          columns={[
            { title: '时间', dataIndex: 'at', width: 130 },
            { title: '实验', dataIndex: 'title' },
            {
              title: '场景',
              dataIndex: 'scenario',
              width: 130,
              render: (s: ModuleKind) => <Tag color="blue">{MODULES[s].label}</Tag>,
            },
            {
              title: '完成度',
              dataIndex: 'completion',
              width: 170,
              render: (c: number) => (
                <Space>
                  <div style={{ width: 70, height: 6, background: '#16253f', borderRadius: 3, overflow: 'hidden' }}>
                    <div style={{ width: `${c}%`, height: '100%', background: 'linear-gradient(90deg,#4c8dff,#34d399)' }} />
                  </div>
                  <span className="mono" style={{ fontSize: 12.5 }}>{c}%</span>
                </Space>
              ),
            },
            {
              title: '状态',
              dataIndex: 'status',
              width: 100,
              render: (s: string) => (
                <Tag color={s === '已完成' ? 'success' : s === '超时' ? 'default' : 'warning'}>{s}</Tag>
              ),
            },
            { title: '时长', dataIndex: 'duration', width: 120 },
            {
              title: '操作',
              width: 140,
              render: (_: unknown, r: ViewRow) => (
                <Space>
                  <Button size="small" type="link" onClick={() => view(r)}>
                    查看记录
                  </Button>
                  <Button size="small" type="link" onClick={() => navigate(`/labs/${r.labId}`)}>
                    重来
                  </Button>
                </Space>
              ),
            },
          ]}
        />
      </div>
    </div>
  );
}
