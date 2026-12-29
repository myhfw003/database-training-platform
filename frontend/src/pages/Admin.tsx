import { useCallback, useEffect, useState } from 'react';
import {
  Alert, App, Button, Card, Col, Descriptions, Form, Input, InputNumber, List, Modal, Popconfirm,
  Progress, Row, Space, Statistic, Switch, Table, Tag,
} from 'antd';
import { api, postJson, putJson } from '../api';

// ---------- A1 用户管理 ----------

type AdminUserRow = {
  id: number;
  username: string;
  displayName: string;
  isAdmin: boolean;
  disabled: boolean;
  disabledAt: string | null;
  createdAt: string;
};

export function AdminUsersPage() {
  const { message } = App.useApp();
  const [rows, setRows] = useState<AdminUserRow[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [query, setQuery] = useState('');
  const [loading, setLoading] = useState(true);
  const [resetTarget, setResetTarget] = useState<AdminUserRow | null>(null);
  const [newPassword, setNewPassword] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const data = await api<{ items: AdminUserRow[]; total: number }>(
        `/api/v1/admin/users?page=${page}&pageSize=20&query=${encodeURIComponent(query)}`,
      );
      setRows(data.items);
      setTotal(data.total);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '加载失败');
    } finally {
      setLoading(false);
    }
  }, [page, query, message]);

  useEffect(() => {
    load();
  }, [load]);

  const toggle = async (row: AdminUserRow) => {
    try {
      await api(`/api/v1/admin/users/${row.id}/${row.disabled ? 'enable' : 'disable'}`, { method: 'POST' });
      message.success(row.disabled ? '已启用' : '已禁用');
      await load();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '操作失败');
    }
  };

  const doReset = async () => {
    if (!resetTarget) return;
    try {
      await postJson(`/api/v1/admin/users/${resetTarget.id}/reset-password`, { newPassword });
      message.success('密码已重置');
      setResetTarget(null);
      setNewPassword('');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '重置失败');
    }
  };

  return (
    <Card
      title="用户管理"
      extra={
        <Space>
          <Input.Search
            allowClear
            placeholder="搜索用户名或姓名"
            onSearch={(v) => {
              setPage(1);
              setQuery(v);
            }}
            style={{ width: 240 }}
          />
          <Button onClick={() => load()}>刷新</Button>
        </Space>
      }
    >
      <Table<AdminUserRow>
        rowKey="id"
        loading={loading}
        dataSource={rows}
        pagination={{ current: page, pageSize: 20, total, onChange: setPage }}
        columns={[
          { title: 'ID', dataIndex: 'id', width: 80 },
          { title: '用户名', dataIndex: 'username' },
          { title: '姓名', dataIndex: 'displayName' },
          { title: '角色', width: 100, render: (_, r) => (r.isAdmin ? <Tag color="blue">管理员</Tag> : <Tag>用户</Tag>) },
          { title: '状态', width: 100, render: (_, r) => (r.disabled ? <Tag color="red">已禁用</Tag> : <Tag color="green">正常</Tag>) },
          { title: '注册时间', width: 190, render: (_, r) => new Date(r.createdAt).toLocaleString() },
          {
            title: '操作',
            width: 200,
            render: (_, r) => (
              <Space>
                <Popconfirm
                  title={r.disabled ? '启用该用户？' : '禁用该用户？'}
                  description={r.disabled ? undefined : '禁用后该用户所有登录令牌立即失效'}
                  onConfirm={() => toggle(r)}
                >
                  <Button size="small" danger={!r.disabled}>{r.disabled ? '启用' : '禁用'}</Button>
                </Popconfirm>
                <Button size="small" onClick={() => setResetTarget(r)}>重置密码</Button>
              </Space>
            ),
          },
        ]}
      />
      <Modal
        open={resetTarget !== null}
        title={`重置 ${resetTarget?.username ?? ''} 的密码`}
        onOk={doReset}
        onCancel={() => {
          setResetTarget(null);
          setNewPassword('');
        }}
        okText="重置"
      >
        <Input.Password
          placeholder="新密码（至少 8 位）"
          value={newPassword}
          onChange={(e) => setNewPassword(e.target.value)}
        />
        <Alert style={{ marginTop: 12 }} type="warning" showIcon message="重置后该用户需用新密码重新登录" />
      </Modal>
    </Card>
  );
}

// ---------- A2 平台配置 ----------

type Settings = {
  allowCustomCheck: boolean;
  workerConcurrency: number;
  retentionMinutes: number;
  packageReviewRequired: boolean;
  imageWhitelist: string[];
  updatedAt: string | null;
};

export function AdminSettingsPage() {
  const { message, modal } = App.useApp();
  const [settings, setSettings] = useState<Settings | null>(null);
  const [allowCustomCheck, setAllowCustomCheck] = useState(false);
  const [workerConcurrency, setWorkerConcurrency] = useState(5);
  const [retentionMinutes, setRetentionMinutes] = useState(180);
  const [packageReviewRequired, setPackageReviewRequired] = useState(true);
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    try {
      const data = await api<Settings>('/api/v1/admin/settings');
      setSettings(data);
      setAllowCustomCheck(data.allowCustomCheck);
      setWorkerConcurrency(data.workerConcurrency);
      setRetentionMinutes(data.retentionMinutes);
      setPackageReviewRequired(data.packageReviewRequired);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '加载失败');
    }
  }, [message]);

  useEffect(() => {
    load();
  }, [load]);

  const save = () => {
    modal.confirm({
      title: '确认修改平台配置？',
      content: '配置会写入平台数据目录，部分项需重启 Worker 后生效（customCheck 开关与并发）。',
      okText: '确认保存',
      onOk: async () => {
        setSaving(true);
        try {
          await putJson('/api/v1/admin/settings', { allowCustomCheck, workerConcurrency, retentionMinutes, packageReviewRequired });
          message.success('已保存');
          await load();
        } catch (e) {
          message.error(e instanceof Error ? e.message : '保存失败');
        } finally {
          setSaving(false);
        }
      },
    });
  };

  if (!settings) return <Card loading title="平台配置" />;

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card title="平台配置" extra={<Button onClick={() => load()}>刷新</Button>}>
        <Form layout="vertical" style={{ maxWidth: 560 }}>
          <Form.Item label="customCheck 开关" extra="需同时由实验包 limits.allowCustomCheck 声明；修改后需重启 Worker 立即生效">
            <Switch checked={allowCustomCheck} onChange={setAllowCustomCheck} />
          </Form.Item>
          <Form.Item label="Worker 并发上限（每 Worker 同时 Provisioning）">
            <InputNumber min={1} max={20} value={workerConcurrency} onChange={(v) => setWorkerConcurrency(v ?? 5)} />
          </Form.Item>
          <Form.Item label="终态保留期（分钟）">
            <InputNumber min={5} max={1440} value={retentionMinutes} onChange={(v) => setRetentionMinutes(v ?? 180)} />
          </Form.Item>
          <Form.Item label="上传任务包需管理员审核" extra="开启后，用户上传的版本须先通过试运行（100%）并由管理员在“实验包列表”中审核通过，作者才能发布">
            <Switch checked={packageReviewRequired} onChange={setPackageReviewRequired} />
          </Form.Item>
          <Button type="primary" loading={saving} onClick={save}>保存配置</Button>
        </Form>
      </Card>
      <Card title="镜像白名单（只读）" extra={<Tag>修改需编辑 deploy/whitelist.txt 并重启 API</Tag>}>
        <List
          size="small"
          dataSource={settings.imageWhitelist}
          renderItem={(item) => <List.Item><code>{item}</code></List.Item>}
          locale={{ emptyText: '白名单为空' }}
        />
      </Card>
    </Space>
  );
}

// ---------- A3 系统状态 ----------

type StatusResp = {
  status: 'healthy' | 'degraded' | 'unhealthy';
  components: { name: string; status: 'healthy' | 'unhealthy'; detail?: string | null }[];
  metrics: {
    queueLength: number;
    activeAttempts: number;
    activeContainers: number;
    diskUsedPercent: number;
    diskFreeBytes: number;
    checkedAt: string;
  };
};

export function AdminStatusPage() {
  const { message } = App.useApp();
  const [data, setData] = useState<StatusResp | null>(null);
  const [loading, setLoading] = useState(true);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setData(await api<StatusResp>('/api/v1/admin/status'));
    } catch (e) {
      message.error(e instanceof Error ? e.message : '加载失败');
    } finally {
      setLoading(false);
    }
  }, [message]);

  useEffect(() => {
    load();
    const timer = setInterval(load, 15000);
    return () => clearInterval(timer);
  }, [load]);

  const colorOf = (s: string) => (s === 'healthy' ? 'green' : s === 'degraded' ? 'orange' : 'red');
  const textOf = (s: string) => (s === 'healthy' ? '正常' : s === 'degraded' ? '降级' : '异常');

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card
        title="系统状态"
        loading={loading && !data}
        extra={<Button onClick={() => load()}>立即刷新</Button>}
      >
        {data && (
          <>
            <Descriptions column={2} style={{ marginBottom: 16 }}>
              <Descriptions.Item label="整体状态">
                <Tag color={colorOf(data.status)}>{textOf(data.status)}</Tag>
              </Descriptions.Item>
              <Descriptions.Item label="检查时间">{new Date(data.metrics.checkedAt).toLocaleString()}</Descriptions.Item>
              {data.components.map((c) => (
                <Descriptions.Item key={c.name} label={c.name}>
                  <Tag color={colorOf(c.status)}>{textOf(c.status)}</Tag>
                  {c.detail ? <span style={{ color: '#888' }}>{c.detail}</span> : null}
                </Descriptions.Item>
              ))}
            </Descriptions>
            <Row gutter={16}>
              <Col span={6}><Statistic title="队列长度" value={data.metrics.queueLength} /></Col>
              <Col span={6}><Statistic title="活跃尝试" value={data.metrics.activeAttempts} /></Col>
              <Col span={6}><Statistic title="活跃容器" value={data.metrics.activeContainers} /></Col>
              <Col span={6}>
                <Statistic title="磁盘使用率" value={data.metrics.diskUsedPercent} suffix="%" />
                <Progress
                  percent={data.metrics.diskUsedPercent}
                  status={data.metrics.diskUsedPercent >= 95 ? 'exception' : 'normal'}
                  showInfo={false}
                />
                <span style={{ color: '#888' }}>
                  剩余 {Math.round(data.metrics.diskFreeBytes / 1024 / 1024 / 1024 * 10) / 10} GiB
                </span>
              </Col>
            </Row>
          </>
        )}
      </Card>
    </Space>
  );
}

// ---------- A4 实验包列表与全平台统计 ----------

type AdminStats = {
  users: { total: number; disabled: number; admin: number };
  tasks: number;
  packagesByState: Record<string, number>;
  attemptsByStatus: Record<string, number>;
  avgCompletionOfCompleted: number;
  completedByScenario: { scenario: string; name: string; completed: number }[];
};

type AdminPackageRow = {
  slug: string;
  scenario: { slug: string; name: string };
  activeVersionId: number | null;
  versions: {
    version: string; title: string; state: string; trialPassedAt: string | null;
    reviewedAt: string | null; reviewedBy: number | null; reviewRequired: boolean; publishedAt: string | null;
  }[];
};

const pkgStateText: Record<string, string> = { published: '已发布', trial: '试运行', deprecated: '已下线', draft: '草稿' };
const pkgStateColor: Record<string, string> = { published: 'success', trial: 'processing', deprecated: 'default', draft: 'default' };

export function AdminLabsPage() {
  const { message, modal } = App.useApp();
  const [stats, setStats] = useState<AdminStats | null>(null);
  const [packages, setPackages] = useState<AdminPackageRow[]>([]);
  const [loading, setLoading] = useState(true);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const [st, pkgs] = await Promise.all([
        api<AdminStats>('/api/v1/admin/stats'),
        api<AdminPackageRow[]>('/api/v1/packages'),
      ]);
      setStats(st);
      setPackages(pkgs);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '加载失败');
    } finally {
      setLoading(false);
    }
  }, [message]);

  useEffect(() => {
    load();
  }, [load]);

  const unpublish = (slug: string, version: string) => {
    modal.confirm({
      title: `下线 ${slug} ${version}？`,
      content: '下线后用户不能新开该版本实验，进行中的尝试不受影响。',
      okText: '下线',
      okButtonProps: { danger: true },
      onOk: async () => {
        try {
          await postJson(`/api/v1/admin/packages/${slug}/versions/${version}/unpublish`, {});
          message.success('已下线');
          await load();
        } catch (e) {
          message.error(e instanceof Error ? e.message : '下线失败');
        }
      },
    });
  };

  const approve = (slug: string, version: string) => {
    modal.confirm({
      title: `审核通过 ${slug} ${version}？`,
      content: '审核通过后作者即可发布该版本；请确认已了解该实验包的检查点与参考解答内容。',
      okText: '审核通过',
      onOk: async () => {
        try {
          await postJson(`/api/v1/admin/packages/${slug}/versions/${version}/approve`, {});
          message.success('已审核通过');
          await load();
        } catch (e) {
          message.error(e instanceof Error ? e.message : '审核失败');
        }
      },
    });
  };

  const versionRows = packages.flatMap((p) =>
    p.versions.map((v) => ({ ...v, slug: p.slug, scenarioName: p.scenario?.name ?? '' })),
  );

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <Card title="全平台统计" loading={loading && !stats} extra={<Button onClick={() => load()}>刷新</Button>}>
        {stats && (
          <>
            <Row gutter={16} style={{ marginBottom: 16 }}>
              <Col span={4}><Statistic title="用户总数" value={stats.users.total} /></Col>
              <Col span={4}><Statistic title="已禁用" value={stats.users.disabled} /></Col>
              <Col span={4}><Statistic title="管理员" value={stats.users.admin} /></Col>
              <Col span={4}><Statistic title="实验总数" value={stats.tasks} /></Col>
              <Col span={4}><Statistic title="已发布版本" value={stats.packagesByState.published ?? 0} /></Col>
              <Col span={4}><Statistic title="完成平均完成度" value={stats.avgCompletionOfCompleted} suffix="%" /></Col>
            </Row>
            <Descriptions column={2}>
              <Descriptions.Item label="尝试状态分布">
                <Space wrap>
                  {Object.entries(stats.attemptsByStatus).map(([k, v]) => (
                    <Tag key={k}>{k}：{v}</Tag>
                  ))}
                </Space>
              </Descriptions.Item>
              <Descriptions.Item label="各场景完成次数">
                <Space wrap>
                  {stats.completedByScenario.map((s) => (
                    <Tag key={s.scenario}>{s.name}：{s.completed}</Tag>
                  ))}
                </Space>
              </Descriptions.Item>
            </Descriptions>
          </>
        )}
      </Card>

      <Card title="实验包列表">
        <Table
          rowKey={(r) => `${r.slug}@${r.version}`}
          loading={loading}
          dataSource={versionRows}
          pagination={false}
          columns={[
            { title: '实验 slug', dataIndex: 'slug', width: 180 },
            { title: '标题', dataIndex: 'title' },
            { title: '版本', dataIndex: 'version', width: 90 },
            { title: '场景', dataIndex: 'scenarioName', width: 120 },
            { title: '状态', width: 100, render: (_, r) => <Tag color={pkgStateColor[r.state]}>{pkgStateText[r.state] ?? r.state}</Tag> },
            {
              title: '审核',
              width: 100,
              render: (_, r) =>
                r.reviewedAt ? (
                  <Tag color="success">已审核</Tag>
                ) : r.state === 'trial' && r.trialPassedAt && r.reviewRequired ? (
                  <Button size="small" type="primary" onClick={() => approve(r.slug, r.version)}>审核通过</Button>
                ) : (
                  <span style={{ color: '#999' }}>—</span>
                ),
            },
            {
              title: '操作',
              width: 120,
              render: (_, r) =>
                r.state === 'published' ? (
                  <Button size="small" danger onClick={() => unpublish(r.slug, r.version)}>下线</Button>
                ) : null,
            },
          ]}
        />
      </Card>
    </Space>
  );
}
