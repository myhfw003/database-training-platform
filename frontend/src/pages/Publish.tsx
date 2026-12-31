import { useCallback, useEffect, useState } from 'react';
import { Alert, App, Button, Form, Progress, Select, Space, Table, Tag, Upload } from 'antd';
import { InboxOutlined } from '@ant-design/icons';
import { api, postJson, type Scenario } from '../api';
import PageHeader from '../components/PageHeader';

type TrialInfo = { attemptId: number; status: string; completion: number; updatedAt: string } | null;
type VersionRow = {
  version: string;
  title: string;
  state: string;
  checkpointCount: number;
  trialPassedAt: string | null;
  publishedAt: string | null;
  archivedAt: string | null;
  trial: TrialInfo;
};
type PackageRow = {
  slug: string;
  scenario: { slug: string; name: string };
  activeVersionId: number | null;
  updatedAt: string;
  versions: VersionRow[];
};
type TaskStat = {
  slug: string;
  title: string;
  scenario: string;
  attempts: number;
  completed: number;
  completedUsers: number;
  avgCompletion: number;
  checkpoints: { id: string; title: string; weight: number; attempts: number; met: number; rate: number }[];
};

const stateColor: Record<string, string> = { trial: 'processing', published: 'success', deprecated: 'default', draft: 'default' };
const stateText: Record<string, string> = { trial: '试运行', published: '已发布', deprecated: '已下线', draft: '草稿' };

export default function PublishPage() {
  const { message, modal } = App.useApp();
  const [scenarios, setScenarios] = useState<Scenario[]>([]);
  const [packages, setPackages] = useState<PackageRow[]>([]);
  const [stats, setStats] = useState<TaskStat[]>([]);
  const [loading, setLoading] = useState(true);
  const [uploading, setUploading] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const [lastResult, setLastResult] = useState<{ ok: boolean; text: string; errors?: string[] } | null>(null);
  const [scenario, setScenario] = useState<string | undefined>();

  const reload = useCallback(async () => {
    try {
      const [pkgs, st] = await Promise.all([
        api<PackageRow[]>('/api/v1/packages'),
        api<{ tasks: TaskStat[] }>('/api/v1/me/stats'),
      ]);
      setPackages(pkgs);
      setStats(st.tasks);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '加载失败');
    } finally {
      setLoading(false);
    }
  }, [message]);

  useEffect(() => {
    reload();
    api<Scenario[]>('/api/v1/scenarios').then(setScenarios).catch(() => {});
  }, [reload]);

  const uploadZip = async (file: File) => {
    if (!scenario) {
      message.warning('请先选择所属场景');
      return false;
    }
    setUploading(true);
    setLastResult(null);
    try {
      const form = new FormData();
      form.append('package', file);
      form.append('scenario', scenario);
      const resp = await api<{ taskSlug: string; version: string }>('/api/v1/packages', { method: 'POST', body: form });
      setLastResult({ ok: true, text: `上传通过：${resp.taskSlug} ${resp.version}，可以发起试运行` });
      message.success('上传并校验通过');
      await reload();
    } catch (e) {
      const err = e as { message?: string; payload?: { errors?: string[] } };
      setLastResult({ ok: false, text: err.message ?? '上传失败', errors: err.payload?.errors });
    } finally {
      setUploading(false);
    }
    return false;
  };

  const startTrial = async (slug: string, version: string) => {
    setBusy(`${slug}@${version}:trial`);
    try {
      const resp = await postJson<{ attemptId: number }>(`/api/v1/packages/${slug}/versions/${version}/trial-run`, {});
      message.success(`试运行已启动（尝试编号 ${resp.attemptId}），请在工作区完成到 100%`);
      await reload();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '试运行启动失败');
    } finally {
      setBusy(null);
    }
  };

  const publish = (slug: string, version: string) => {
    modal.confirm({
      title: `发布 ${slug} ${version}？`,
      content: '发布后该版本内容不可修改，旧版本会被自动下线。',
      okText: '发布',
      onOk: async () => {
        setBusy(`${slug}@${version}:publish`);
        try {
          await postJson(`/api/v1/packages/${slug}/versions/${version}/publish`, {});
          message.success('已发布');
          await reload();
        } catch (e) {
          message.error(e instanceof Error ? e.message : '发布失败');
        } finally {
          setBusy(null);
        }
      },
    });
  };

  const rows = packages.flatMap((p) => p.versions.map((v) => ({ ...v, slug: p.slug, scenarioName: p.scenario?.name ?? '' })));

  return (
    <div>
      <PageHeader
        title="发布实验包"
        subtitle="上传 zip 实验包后自动执行静态检查；通过试运行（完成度 100%）并经管理员审核后可发布。"
        extra={<Button onClick={() => reload()}>刷新</Button>}
      />

      <div style={{ display: 'grid', gap: 18 }}>
        <section className="surface">
          <div className="surface-head">
            <h2 className="surface-title">上传实验包</h2>
          </div>
          <div className="surface-body">
            <Form layout="inline" style={{ marginBottom: 16 }}>
              <Form.Item label="所属场景" required>
                <Select
                  style={{ width: 220 }}
                  placeholder="选择场景"
                  value={scenario}
                  onChange={setScenario}
                  options={scenarios.map((s) => ({ value: s.slug, label: s.name }))}
                />
              </Form.Item>
            </Form>
            <Upload.Dragger
              accept=".zip"
              multiple={false}
              showUploadList={false}
              disabled={uploading}
              beforeUpload={(file) => {
                void uploadZip(file as unknown as File);
                return false;
              }}
            >
              <p className="ant-upload-drag-icon">
                <InboxOutlined />
              </p>
              <p className="ant-upload-text">点击或拖拽 task.yaml 所在的 zip 实验包到此处</p>
              <p className="ant-upload-hint">上传后立即执行结构化与静态检查；通过后进入试运行状态</p>
            </Upload.Dragger>
            {lastResult && (
              <Alert
                style={{ marginTop: 16 }}
                type={lastResult.ok ? 'success' : 'error'}
                showIcon
                message={lastResult.text}
                description={lastResult.errors?.length ? <ul>{lastResult.errors.map((x, i) => <li key={i}>{x}</li>)}</ul> : undefined}
              />
            )}
          </div>
        </section>

        <section className="surface">
          <div className="surface-head">
            <h2 className="surface-title">
              我的实验包 <span className="section-count">{rows.length} 个版本</span>
            </h2>
          </div>
          <Table
            rowKey={(r) => `${r.slug}@${r.version}`}
            loading={loading}
            dataSource={rows}
            pagination={false}
            columns={[
              { title: '实验 slug', dataIndex: 'slug', width: 180, render: (v: string) => <span style={{ fontFamily: 'var(--mono)', fontSize: 12 }}>{v}</span> },
              { title: '标题', dataIndex: 'title' },
              { title: '版本', dataIndex: 'version', width: 80 },
              { title: '场景', dataIndex: 'scenarioName', width: 110, render: (v: string) => <span className="muted">{v}</span> },
              { title: '状态', width: 100, render: (_, r) => <Tag color={stateColor[r.state]}>{stateText[r.state] ?? r.state}</Tag> },
              {
                title: '试运行',
                width: 220,
                render: (_, r) =>
                  r.trial ? (
                    <Space>
                      <Tag>{r.trial.status}</Tag>
                      <Progress percent={Number(r.trial.completion)} size="small" style={{ width: 100 }} strokeColor="#5CE1E6" />
                    </Space>
                  ) : (
                    <span className="muted">未运行</span>
                  ),
              },
              {
                title: '操作',
                width: 190,
                render: (_, r) => (
                  <Space>
                    <Button
                      size="small"
                      disabled={r.state !== 'trial' || busy !== null}
                      loading={busy === `${r.slug}@${r.version}:trial`}
                      onClick={() => startTrial(r.slug, r.version)}
                    >
                      试运行
                    </Button>
                    <Button
                      size="small"
                      type="primary"
                      disabled={r.state !== 'trial' || !r.trialPassedAt || busy !== null}
                      loading={busy === `${r.slug}@${r.version}:publish`}
                      onClick={() => publish(r.slug, r.version)}
                    >
                      发布
                    </Button>
                  </Space>
                ),
              },
            ]}
          />
        </section>

        <section className="surface">
          <div className="surface-head">
            <h2 className="surface-title">
              实验统计 <span className="section-count">{stats.length} 个实验</span>
            </h2>
          </div>
          <div className="surface-body">
            {stats.length === 0 ? (
              <div className="empty-hint">暂无统计数据</div>
            ) : (
              <div style={{ display: 'grid', gap: 14 }}>
                {stats.map((t) => (
                  <div key={t.slug} className="surface" style={{ background: 'var(--surface-2)' }}>
                    <div className="surface-head" style={{ padding: '12px 16px' }}>
                      <h3 className="surface-title" style={{ fontSize: 13.5 }}>
                        {t.title} <span className="section-count">{t.slug}</span>
                      </h3>
                    </div>
                    <div className="surface-body" style={{ padding: 16 }}>
                      <div className="stat-row" style={{ marginBottom: 14 }}>
                        <div className="stat-tile" style={{ background: 'transparent' }}>
                          <div className="stat-label">尝试次数</div>
                          <div className="stat-value">{t.attempts}</div>
                        </div>
                        <div className="stat-tile" style={{ background: 'transparent' }}>
                          <div className="stat-label">完成次数</div>
                          <div className="stat-value">{t.completed}</div>
                        </div>
                        <div className="stat-tile" style={{ background: 'transparent' }}>
                          <div className="stat-label">完成人数</div>
                          <div className="stat-value">{t.completedUsers}</div>
                        </div>
                        <div className="stat-tile" style={{ background: 'transparent' }}>
                          <div className="stat-label">平均完成度</div>
                          <div className="stat-value primary">{t.avgCompletion}%</div>
                        </div>
                      </div>
                      {t.checkpoints.map((c) => (
                        <div className="checkpoint-row" key={c.id} style={{ padding: '8px 0' }}>
                          <span style={{ flex: 1, fontSize: 13 }}>{c.title}</span>
                          <span className="muted" style={{ fontSize: 12 }}>
                            权重 {c.weight}
                          </span>
                          <span className="pill" style={{ minWidth: 92, justifyContent: 'center' }}>
                            {c.attempts > 0 ? `${Math.round(c.rate * 100)}%（${c.met}/${c.attempts}）` : '—'}
                          </span>
                        </div>
                      ))}
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </section>
      </div>
    </div>
  );
}
