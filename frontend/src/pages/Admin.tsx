import { useCallback, useEffect, useState } from 'react';
import {
  Alert, App, Button, Form, Input, InputNumber, List, Modal, Popconfirm, Progress, Space, Switch, Table, Tag,
} from 'antd';
import { api, postJson, putJson } from '../api';
import PageHeader from '../components/PageHeader';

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
    <div>
      <PageHeader
        title="用户管理"
        subtitle="查看平台用户、禁用异常账号或重置密码。"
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
      />

      <section className="surface">
        <Table<AdminUserRow>
          rowKey="id"
          loading={loading}
          dataSource={rows}
          pagination={{ current: page, pageSize: 20, total, onChange: setPage }}
          columns={[
            { title: 'ID', dataIndex: 'id', width: 80, render: (v: number) => <span style={{ fontFamily: 'var(--mono)', fontSize: 12 }}>{v}</span> },
            { title: '用户名', dataIndex: 'username' },
            { title: '姓名', dataIndex: 'displayName' },
            { title: '角色', width: 100, render: (_, r) => (r.isAdmin ? <Tag color="cyan">管理员</Tag> : <Tag>用户</Tag>) },
            { title: '状态', width: 100, render: (_, r) => (r.disabled ? <Tag color="red">已禁用</Tag> : <Tag color="green">正常</Tag>) },
            { title: '注册时间', width: 180, render: (_, r) => <span className="muted">{new Date(r.createdAt).toLocaleString()}</span> },
            {
              title: '操作',
              width: 190,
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
      </section>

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
    </div>
  );
}

// ---------- A2 平台配置 ----------

type Settings = {
  allowCustomCheck: boolean;
  workerConcurrency: number;
  retentionMinutes: number;
  packageReviewRequired: boolean;
  studyGuideEnabled: boolean;
  onboardingEnabled: boolean;
  reviewEnabled: boolean;
  maxActiveAttempts: number;
  imageWhitelist: string[];
  updatedAt: string | null;
};

export function AdminSettingsPage() {
  const { message, modal } = App.useApp();
  const [settings, setSettings] = useState<Settings | null>(null);
  const [allowCustomCheck, setAllowCustomCheck] = useState(false);
  const [workerConcurrency, setWorkerConcurrency] = useState(12);
  const [retentionMinutes, setRetentionMinutes] = useState(180);
  const [packageReviewRequired, setPackageReviewRequired] = useState(true);
  const [studyGuideEnabled, setStudyGuideEnabled] = useState(true);
  const [onboardingEnabled, setOnboardingEnabled] = useState(true);
  const [reviewEnabled, setReviewEnabled] = useState(true);
  const [maxActiveAttempts, setMaxActiveAttempts] = useState(60);
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    try {
      const data = await api<Settings>('/api/v1/admin/settings');
      setSettings(data);
      setAllowCustomCheck(data.allowCustomCheck);
      setWorkerConcurrency(data.workerConcurrency);
      setRetentionMinutes(data.retentionMinutes);
      setPackageReviewRequired(data.packageReviewRequired);
      setStudyGuideEnabled(data.studyGuideEnabled);
      setOnboardingEnabled(data.onboardingEnabled);
      setReviewEnabled(data.reviewEnabled);
      setMaxActiveAttempts(data.maxActiveAttempts ?? 60);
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
          await putJson('/api/v1/admin/settings', {
            allowCustomCheck, workerConcurrency, retentionMinutes, packageReviewRequired,
            studyGuideEnabled, onboardingEnabled, reviewEnabled, maxActiveAttempts,
          });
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

  if (!settings) {
    return (
      <div>
        <PageHeader title="平台配置" subtitle="调整 Worker 并发、终态保留期与任务包审核策略。" />
        <div className="surface empty-hint">加载中…</div>
      </div>
    );
  }

  return (
    <div>
      <PageHeader
        title="平台配置"
        subtitle="调整 Worker 并发、终态保留期与任务包审核策略；修改后部分项需重启 Worker 生效。"
        extra={<Button onClick={() => load()}>刷新</Button>}
      />

      <div className="detail-grid">
        <section className="surface">
          <div className="surface-head">
            <h2 className="surface-title">运行参数</h2>
          </div>
          <div className="surface-body">
            <Form layout="vertical" style={{ maxWidth: 520 }}>
              <Form.Item label="customCheck 开关" extra="需同时由实验包 limits.allowCustomCheck 声明；修改后需重启 Worker 立即生效">
                <Switch checked={allowCustomCheck} onChange={setAllowCustomCheck} />
              </Form.Item>
              <Form.Item label="Worker 并发上限（每 Worker 同时 Provisioning）">
                <InputNumber min={1} max={20} value={workerConcurrency} onChange={(v) => setWorkerConcurrency(v ?? 12)} />
              </Form.Item>
              <Form.Item label="终态保留期（分钟）">
                <InputNumber min={5} max={1440} value={retentionMinutes} onChange={(v) => setRetentionMinutes(v ?? 180)} />
              </Form.Item>
              <Form.Item label="上传任务包需管理员审核" extra="开启后，用户上传的版本须先通过试运行（100%）并由管理员在“实验包列表”中审核通过，作者才能发布">
                <Switch checked={packageReviewRequired} onChange={setPackageReviewRequired} />
              </Form.Item>
              <Form.Item label="实验分步引导与分级提示" extra="关闭后工作区不显示分步引导面板与提示按钮；单个实验仍可在任务包 guide.enabled 中单独关闭">
                <Switch checked={studyGuideEnabled} onChange={setStudyGuideEnabled} />
              </Form.Item>
              <Form.Item label="首次登录新手引导" extra="关闭后新用户登录不再自动弹出平台使用引导">
                <Switch checked={onboardingEnabled} onChange={setOnboardingEnabled} />
              </Form.Item>
              <Form.Item label="完成后复盘区" extra="关闭后完成记录页不展示复盘（知识点小结、参考答案要点、常见踩坑）">
                <Switch checked={reviewEnabled} onChange={setReviewEnabled} />
              </Form.Item>
              <Form.Item label="全局活跃沙箱上限" extra="provisioning + ready + active 的沙箱总数上限（0 表示不限制）。达到上限后新实验进入排队，等有沙箱结束后自动补位；60 约对应 45 GiB 最坏内存，150 人在线建议保持 60">
                <InputNumber min={0} max={500} value={maxActiveAttempts} onChange={(v) => setMaxActiveAttempts(v ?? 60)} />
              </Form.Item>
              <Button type="primary" loading={saving} onClick={save}>保存配置</Button>
            </Form>
          </div>
        </section>

        <section className="surface">
          <div className="surface-head">
            <h2 className="surface-title">镜像白名单（只读）</h2>
            <Tag style={{ marginInlineEnd: 0 }}>编辑 deploy/whitelist.txt 并重启 API</Tag>
          </div>
          <div className="surface-body" style={{ paddingTop: 6, paddingBottom: 6 }}>
            <List
              size="small"
              dataSource={settings.imageWhitelist}
              renderItem={(item) => (
                <List.Item>
                  <code style={{ fontSize: 12, color: 'var(--text-2)' }}>{item}</code>
                </List.Item>
              )}
              locale={{ emptyText: '白名单为空' }}
            />
          </div>
        </section>
      </div>
    </div>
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
    <div>
      <PageHeader
        title="系统状态"
        subtitle="平台各组件健康状况与资源占用，每 15 秒自动刷新。"
        extra={<Button onClick={() => load()}>立即刷新</Button>}
      />

      {loading && !data ? (
        <div className="surface empty-hint">加载中…</div>
      ) : data ? (
        <div style={{ display: 'grid', gap: 18 }}>
          <div className="stat-row">
            <div className="stat-tile">
              <div className="stat-label">整体状态</div>
              <div className="stat-value" style={{ fontSize: 18, color: data.status === 'healthy' ? 'var(--success)' : data.status === 'degraded' ? 'var(--warning)' : 'var(--danger)' }}>
                {textOf(data.status)}
              </div>
              <div className="stat-extra">{new Date(data.metrics.checkedAt).toLocaleString()}</div>
            </div>
            <div className="stat-tile">
              <div className="stat-label">队列长度</div>
              <div className="stat-value">{data.metrics.queueLength}</div>
            </div>
            <div className="stat-tile">
              <div className="stat-label">活跃尝试</div>
              <div className="stat-value" style={{ color: 'var(--primary)' }}>{data.metrics.activeAttempts}</div>
            </div>
            <div className="stat-tile">
              <div className="stat-label">活跃容器</div>
              <div className="stat-value">{data.metrics.activeContainers}</div>
            </div>
            <div className="stat-tile">
              <div className="stat-label">磁盘使用率</div>
              <div className="stat-value">{data.metrics.diskUsedPercent}%</div>
              <Progress
                percent={data.metrics.diskUsedPercent}
                status={data.metrics.diskUsedPercent >= 95 ? 'exception' : 'normal'}
                showInfo={false}
                strokeColor={data.metrics.diskUsedPercent >= 85 ? '#F2B84B' : '#5CE1E6'}
                size="small"
              />
              <div className="stat-extra">
                剩余 {Math.round((data.metrics.diskFreeBytes / 1024 / 1024 / 1024) * 10) / 10} GiB
              </div>
            </div>
          </div>

          <section className="surface">
            <div className="surface-head">
              <h2 className="surface-title">组件健康</h2>
            </div>
            <div className="surface-body" style={{ paddingTop: 6, paddingBottom: 6 }}>
              {data.components.map((c) => (
                <div className="checkpoint-row" key={c.name}>
                  <span style={{ flex: 1, fontSize: 13.5 }}>{c.name}</span>
                  {c.detail && <span className="muted" style={{ fontSize: 12 }}>{c.detail}</span>}
                  <Tag color={colorOf(c.status)} style={{ marginInlineEnd: 0 }}>{textOf(c.status)}</Tag>
                </div>
              ))}
            </div>
          </section>
        </div>
      ) : null}
    </div>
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
    <div>
      <PageHeader
        title="实验包"
        subtitle="全平台统计、实验包版本审核与上下线管理。"
        extra={<Button onClick={() => load()}>刷新</Button>}
      />

      <div style={{ display: 'grid', gap: 18 }}>
        {stats && (
          <>
            <div className="stat-row">
              <div className="stat-tile">
                <div className="stat-label">用户总数</div>
                <div className="stat-value">{stats.users.total}</div>
                <div className="stat-extra">已禁用 {stats.users.disabled} · 管理员 {stats.users.admin}</div>
              </div>
              <div className="stat-tile">
                <div className="stat-label">实验总数</div>
                <div className="stat-value">{stats.tasks}</div>
              </div>
              <div className="stat-tile">
                <div className="stat-label">已发布版本</div>
                <div className="stat-value primary">{stats.packagesByState.published ?? 0}</div>
              </div>
              <div className="stat-tile">
                <div className="stat-label">完成平均完成度</div>
                <div className="stat-value">{stats.avgCompletionOfCompleted}%</div>
              </div>
            </div>

            <section className="surface">
              <div className="surface-head">
                <h2 className="surface-title">分布概览</h2>
              </div>
              <div className="surface-body" style={{ display: 'grid', gap: 12 }}>
                <div>
                  <div className="muted" style={{ fontSize: 12, marginBottom: 6 }}>尝试状态分布</div>
                  <Space wrap size={6}>
                    {Object.entries(stats.attemptsByStatus).map(([k, v]) => (
                      <span key={k} className="pill">
                        {k} <b style={{ color: 'var(--text)' }}>{v}</b>
                      </span>
                    ))}
                  </Space>
                </div>
                <div>
                  <div className="muted" style={{ fontSize: 12, marginBottom: 6 }}>各场景完成次数</div>
                  <Space wrap size={6}>
                    {stats.completedByScenario.map((s) => (
                      <span key={s.scenario} className="pill">
                        {s.name} <b style={{ color: 'var(--text)' }}>{s.completed}</b>
                      </span>
                    ))}
                  </Space>
                </div>
              </div>
            </section>
          </>
        )}

        <section className="surface">
          <div className="surface-head">
            <h2 className="surface-title">
              实验包列表 <span className="section-count">{versionRows.length} 个版本</span>
            </h2>
          </div>
          <Table
            rowKey={(r) => `${r.slug}@${r.version}`}
            loading={loading}
            dataSource={versionRows}
            pagination={false}
            columns={[
              { title: '实验 slug', dataIndex: 'slug', width: 180, render: (v: string) => <span style={{ fontFamily: 'var(--mono)', fontSize: 12 }}>{v}</span> },
              { title: '标题', dataIndex: 'title' },
              { title: '版本', dataIndex: 'version', width: 80 },
              { title: '场景', dataIndex: 'scenarioName', width: 110, render: (v: string) => <span className="muted">{v}</span> },
              { title: '状态', width: 100, render: (_, r) => <Tag color={pkgStateColor[r.state]}>{pkgStateText[r.state] ?? r.state}</Tag> },
              {
                title: '审核',
                width: 110,
                render: (_, r) =>
                  r.reviewedAt ? (
                    <Tag color="success">已审核</Tag>
                  ) : r.state === 'trial' && r.trialPassedAt && r.reviewRequired ? (
                    <Button size="small" type="primary" onClick={() => approve(r.slug, r.version)}>审核通过</Button>
                  ) : (
                    <span className="muted">—</span>
                  ),
              },
              {
                title: '操作',
                width: 110,
                render: (_, r) =>
                  r.state === 'published' ? (
                    <Button size="small" danger onClick={() => unpublish(r.slug, r.version)}>下线</Button>
                  ) : null,
              },
            ]}
          />
        </section>
      </div>
    </div>
  );
}
