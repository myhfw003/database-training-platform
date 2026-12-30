import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import {
  Alert, App, Button, Card, Descriptions, Input, List, Progress, Select, Space, Spin, Table, Tabs, Tag, Typography,
} from 'antd';
import {
  api, auth, postJson, putJson, statusText, type AttemptInfo, type ProgressInfo, type SqlExecResponse,
} from '../api';

const ACTIVE = ['queued', 'provisioning', 'ready', 'active'];
const OPERABLE = ['ready', 'active'];

type FileEntry = { path: string; sizeBytes: number; modifiedAt: string };
type ErModelResp = { version: number; model: Record<string, unknown> | null; locked?: boolean };

export default function WorkspacePage() {
  const { id } = useParams<{ id: string }>();
  const attemptId = Number(id);
  const navigate = useNavigate();
  const { message, modal } = App.useApp();

  const [attempt, setAttempt] = useState<AttemptInfo | null>(null);
  const [progress, setProgress] = useState<ProgressInfo | null>(null);
  const [loading, setLoading] = useState(true);
  const [activeTab, setActiveTab] = useState('brief');
  // 当前操作的数据库角色：multi 拓扑（master/replica、source/target、primary/standby）必须按角色选择
  const [dbRole, setDbRole] = useState('primary');

  // SQL 工作台
  const [sql, setSql] = useState('SELECT 1;');
  const [sqlResult, setSqlResult] = useState<SqlExecResponse | null>(null);
  const [sqlRunning, setSqlRunning] = useState(false);

  // 终端
  const [termOutput, setTermOutput] = useState('');
  const [termInput, setTermInput] = useState('');
  const wsRef = useRef<WebSocket | null>(null);
  const wsRoleRef = useRef<string | null>(null);
  const [termConnected, setTermConnected] = useState(false);

  // 工作区文件
  const [files, setFiles] = useState<FileEntry[]>([]);

  // ER 模型
  const [erModel, setErModel] = useState('{\n  "tables": []\n}');
  const [erVersion, setErVersion] = useState(0);
  const [erDdl, setErDdl] = useState('');
  const [erLocked, setErLocked] = useState(false);

  const controlContainer = async (role: string, action: 'start' | 'stop') => {
    try {
      await postJson(`/api/v1/attempts/${attemptId}/containers/${role}/${action}`, {});
      message.success(action === 'start' ? '已启动容器' : '已停止容器');
      await refresh();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '操作失败');
    }
  };

  const refresh = useCallback(async () => {
    if (!Number.isFinite(attemptId)) return;
    try {
      const [a, p] = await Promise.all([
        api<AttemptInfo>(`/api/v1/attempts/${attemptId}`),
        api<ProgressInfo>(`/api/v1/attempts/${attemptId}/progress`),
      ]);
      setAttempt(a);
      setProgress(p);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '加载失败');
    } finally {
      setLoading(false);
    }
  }, [attemptId, message]);

  useEffect(() => {
    refresh();
    const timer = setInterval(refresh, 2000);
    return () => clearInterval(timer);
  }, [refresh]);

  // 拓扑就绪后把默认角色对齐到实际容器角色（主从/迁移实验没有 primary）
  useEffect(() => {
    if (attempt && attempt.containers.length > 0 && !attempt.containers.some((c) => c.role === dbRole)) {
      setDbRole(attempt.containers[0].role);
    }
  }, [attempt, dbRole]);

  // SignalR 实时事件（同时保留 2 秒轮询兜底）
  useEffect(() => {
    if (!Number.isFinite(attemptId)) return;
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/attempts', { accessTokenFactory: () => auth.accessToken ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    const handler = () => {
      refresh();
    };
    for (const evt of ['AttemptReady', 'AttemptFailed', 'AttemptExpired', 'AttemptCompleted', 'CompletionUpdated', 'QueuePositionChanged', 'TopologyChanged']) {
      connection.on(evt, handler);
    }
    connection.start().catch(() => undefined);
    return () => {
      connection.stop().catch(() => undefined);
    };
  }, [attemptId, refresh]);

  // 进入终端标签时自动申请 ticket 并连接；切换角色时断开重连
  useEffect(() => {
    if (wsRef.current && wsRoleRef.current !== dbRole) {
      wsRef.current.close();
      wsRef.current = null;
      wsRoleRef.current = null;
    }
    if (activeTab !== 'terminal' || !attempt || !OPERABLE.includes(attempt.status) || wsRef.current) return;
    let cancelled = false;
    (async () => {
      try {
        const t = await postJson<{ ticket: string; role: string }>(`/api/v1/attempts/${attemptId}/terminal-ticket`, { role: dbRole });
        if (cancelled) return;
        const proto = location.protocol === 'https:' ? 'wss' : 'ws';
        const ws = new WebSocket(`${proto}://${location.host}/terminal/ws?ticket=${encodeURIComponent(t.ticket)}&role=${encodeURIComponent(t.role)}`);
        wsRef.current = ws;
        wsRoleRef.current = dbRole;
        ws.onopen = () => {
          setTermConnected(true);
          ws.send(JSON.stringify({ type: 'resize', cols: 120, rows: 30 }));
        };
        ws.onmessage = (ev) => setTermOutput((prev) => (prev + String(ev.data)).slice(-20000));
        ws.onclose = () => {
          // 切换角色时会先关闭旧连接再新建，避免旧连接的 onclose 把新连接引用清空
          if (wsRef.current === ws) {
            setTermConnected(false);
            wsRef.current = null;
            wsRoleRef.current = null;
          }
        };
        ws.onerror = () => setTermConnected(false);
      } catch (e) {
        message.error(e instanceof Error ? e.message : '终端连接失败');
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [activeTab, attempt, attemptId, dbRole, message]);

  useEffect(() => {
    return () => {
      wsRef.current?.close();
      wsRef.current = null;
    };
  }, []);

  const loadFiles = useCallback(async () => {
    try {
      setFiles(await api<FileEntry[]>(`/api/v1/attempts/${attemptId}/files`));
    } catch (e) {
      message.error(e instanceof Error ? e.message : '文件列表加载失败');
    }
  }, [attemptId, message]);

  useEffect(() => {
    if (activeTab === 'files') loadFiles();
  }, [activeTab, loadFiles]);

  const loadErModel = useCallback(async () => {
    try {
      const resp = await api<ErModelResp>(`/api/v1/attempts/${attemptId}/er-model`);
      setErVersion(resp.version);
      setErLocked(Boolean(resp.locked));
      if (resp.model) setErModel(JSON.stringify(resp.model, null, 2));
    } catch {
      // 忽略
    }
  }, [attemptId]);

  useEffect(() => {
    if (activeTab === 'er') loadErModel();
  }, [activeTab, loadErModel]);

  if (loading) {
    return (
      <div style={{ display: 'grid', placeItems: 'center', minHeight: 320 }}>
        <Spin />
      </div>
    );
  }
  if (!attempt) {
    return <Typography.Paragraph type="secondary">实验尝试不存在。</Typography.Paragraph>;
  }

  const status = attempt.status;
  const operable = OPERABLE.includes(status);
  const canEnd = status === 'queued' || operable;
  const roleOptions = (attempt.containers.length > 0 ? attempt.containers.map((c) => c.role) : ['primary']).map((r) => ({ label: `角色：${r}`, value: r }));

  const manualCheck = async () => {
    try {
      const resp = await postJson<{ finished: boolean; progress: ProgressInfo }>(`/api/v1/attempts/${attemptId}/check`, {});
      setProgress(resp.progress);
      message[resp.finished ? 'success' : 'info'](resp.finished ? '检查完成' : '判定仍在进行，稍后自动刷新');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '检查失败');
    }
  };

  const useHint = (checkpointId: string, title: string) => {
    modal.confirm({
      title: `查看提示：${title}`,
      content: '查看提示后该检查点的完成度贡献将按 0.5 系数折减，且不可撤销。确认查看？',
      okText: '确认查看',
      cancelText: '取消',
      onOk: async () => {
        try {
          const resp = await postJson<{ hint: string; completion: number }>(`/api/v1/attempts/${attemptId}/hints/${checkpointId}`, {});
          message.info(resp.hint);
          refresh();
        } catch (e) {
          message.error(e instanceof Error ? e.message : '获取提示失败');
        }
      },
    });
  };

  const endAttempt = () => {
    modal.confirm({
      title: '结束本次实验？',
      content: '结束后沙箱将被销毁，当前完成度与检查点结果保留，不可继续操作。',
      okText: '结束实验',
      cancelText: '取消',
      okButtonProps: { danger: true },
      onOk: async () => {
        try {
          await postJson(`/api/v1/attempts/${attemptId}/end`, {});
          message.success('已结束实验');
          refresh();
        } catch (e) {
          message.error(e instanceof Error ? e.message : '结束失败');
        }
      },
    });
  };

  const runSql = async () => {
    if (!sql.trim()) return;
    setSqlRunning(true);
    try {
      setSqlResult(await api<SqlExecResponse>(`/api/v1/attempts/${attemptId}/sql`, { method: 'POST', body: JSON.stringify({ role: dbRole, sql }) }));
      refresh();
    } catch (e) {
      message.error(e instanceof Error ? e.message : '执行失败');
    } finally {
      setSqlRunning(false);
    }
  };

  const sendTermInput = () => {
    if (!wsRef.current || wsRef.current.readyState !== WebSocket.OPEN) return;
    wsRef.current.send(termInput + '\n');
    setTermInput('');
  };

  const downloadFile = async (path: string) => {
    try {
      const resp = await fetch(`/api/v1/attempts/${attemptId}/files/${path.split('/').map(encodeURIComponent).join('/')}`, {
        headers: auth.accessToken ? { Authorization: `Bearer ${auth.accessToken}` } : undefined,
      });
      if (!resp.ok) throw new Error(`下载失败（HTTP ${resp.status}）`);
      const blob = await resp.blob();
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = path.split('/').pop() ?? 'file';
      a.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '下载失败');
    }
  };

  const saveErModel = async () => {
    let parsed: unknown;
    try {
      parsed = JSON.parse(erModel);
    } catch {
      message.error('模型 JSON 格式不正确');
      return;
    }
    try {
      const resp = await putJson<{ version: number }>(`/api/v1/attempts/${attemptId}/er-model`, { model: parsed, baseVersion: erVersion });
      setErVersion(resp.version);
      message.success(`已保存为版本 ${resp.version}`);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '保存失败');
    }
  };

  const generateDdl = async () => {
    try {
      const resp = await postJson<{ engine: string; ddl: string }>(`/api/v1/attempts/${attemptId}/er-model/ddl`, {});
      setErDdl(resp.ddl);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '生成 DDL 失败');
    }
  };

  const importFromSandbox = async () => {
    try {
      const resp = await postJson<{ version: number; model: Record<string, unknown> }>(`/api/v1/attempts/${attemptId}/er-model/import`, { role: dbRole });
      setErVersion(resp.version);
      setErModel(JSON.stringify(resp.model, null, 2));
      message.success(`已从沙箱反向导入（版本 ${resp.version}）`);
    } catch (e) {
      message.error(e instanceof Error ? e.message : '反向导入失败');
    }
  };

  const statusTag = (
    <Tag color={status === 'completed' ? 'success' : operable ? 'processing' : status === 'queued' || status === 'provisioning' ? 'blue' : 'default'}>
      {statusText[status] ?? status}
    </Tag>
  );

  return (
    <Space direction="vertical" size={16} style={{ width: '100%' }}>
      <Card size="small">
        <Space style={{ width: '100%', justifyContent: 'space-between' }} wrap>
          <Space wrap>
            <Typography.Title level={5} style={{ margin: 0 }}>
              {attempt.task?.title ?? `尝试 #${attempt.id}`}
            </Typography.Title>
            {statusTag}
            {attempt.task?.scenario && <Tag>{attempt.task.scenario.name}</Tag>}
            {status === 'queued' && attempt.queuePosition && <Tag color="blue">排队第 {attempt.queuePosition} 位</Tag>}
            {attempt.endReason && <Tag>{attempt.endReason}</Tag>}
          </Space>
          <Space>
            <Button onClick={refresh}>刷新</Button>
            {canEnd && (
              <Button danger onClick={endAttempt}>
                结束实验
              </Button>
            )}
          </Space>
        </Space>
        <Space style={{ marginTop: 12, width: '100%' }} size={24} wrap>
          <div style={{ minWidth: 200, flex: 1 }}>
            <Typography.Text type="secondary">当前完成度</Typography.Text>
            <Progress percent={Number(progress?.completion ?? attempt.completion)} status={status === 'completed' ? 'success' : 'active'} />
          </div>
          <Descriptions size="small" column={2}>
            <Descriptions.Item label="引擎">{attempt.task?.dbEngine}</Descriptions.Item>
            <Descriptions.Item label="拓扑">{attempt.task?.topology}</Descriptions.Item>
            <Descriptions.Item label="截止时间">{new Date(attempt.deadlineAt).toLocaleString()}</Descriptions.Item>
            <Descriptions.Item label="沙箱容器">
              {attempt.containers.length === 0 ? '—' : attempt.containers.map((c) => `${c.role}:${c.state}`).join('，')}
            </Descriptions.Item>
          </Descriptions>
        </Space>
      </Card>

      <Card size="small">
        <Tabs
          activeKey={activeTab}
          onChange={setActiveTab}
          items={[
            {
              key: 'brief',
              label: '任务说明',
              children: (
                <Space direction="vertical" style={{ width: '100%' }} size={12}>
                  {!operable && status !== 'completed' && (
                    <Alert type="info" showIcon message={status === 'queued' || status === 'provisioning' ? '环境准备中，就绪后即可操作' : '实验已结束，以下为冻结结果'} />
                  )}
                  <Space>
                    <Button type="primary" disabled={!operable} onClick={manualCheck}>
                      立即检查
                    </Button>
                    {progress?.lastEvaluation && (
                      <Typography.Text type="secondary">
                        最近判定：{new Date(progress.lastEvaluation.finishedAt).toLocaleTimeString()}（{progress.lastEvaluation.trigger}
                        {progress.lastEvaluation.partial ? '，部分完成' : ''}）
                      </Typography.Text>
                    )}
                  </Space>
                  {progress?.lastEvaluation?.error && <Alert type="warning" showIcon message={progress.lastEvaluation.error} />}
                  <List
                    dataSource={progress?.checkpoints ?? []}
                    renderItem={(cp) => (
                      <List.Item
                        actions={[
                          cp.hintUsed ? (
                            <Typography.Text key="hint" type="secondary" style={{ maxWidth: 420 }}>
                              提示：{cp.hint}
                            </Typography.Text>
                          ) : cp.hasHint ? (
                            <Button key="hint" size="small" disabled={!operable} onClick={() => useHint(cp.id, cp.title)}>
                              查看提示（完成度折减）
                            </Button>
                          ) : null,
                        ].filter(Boolean)}
                      >
                        <List.Item.Meta
                          title={
                            <Space>
                              <Typography.Text>{cp.title}</Typography.Text>
                              <Tag color={cp.status === 'met' ? 'success' : cp.status === 'error' ? 'warning' : 'default'}>
                                {cp.status === 'met' ? '已达成' : cp.status === 'error' ? '判定异常' : '未达成'}
                              </Tag>
                              {cp.hintUsed && <Tag color="orange">已看提示</Tag>}
                            </Space>
                          }
                          description={`权重 ${cp.weight} · 贡献 ${cp.contribution} 分`}
                        />
                      </List.Item>
                    )}
                  />
                </Space>
              ),
            },
            {
              key: 'sql',
              label: 'SQL 工作台',
              children: (
                <Space direction="vertical" style={{ width: '100%' }}>
                  <Input.TextArea
                    className="sql-textarea"
                    rows={6}
                    value={sql}
                    onChange={(e) => setSql(e.target.value)}
                    style={{ fontFamily: 'ui-monospace, SFMono-Regular, Menlo, monospace' }}
                  />
                  <Space wrap>
                    <Select
                      size="small"
                      style={{ width: 140 }}
                      value={dbRole}
                      onChange={(v) => setDbRole(v)}
                      options={roleOptions}
                    />
                    <Button type="primary" loading={sqlRunning} disabled={!operable} onClick={runSql}>
                      执行
                    </Button>
                    <Typography.Text type="secondary">执行结果自动触发判定</Typography.Text>
                  </Space>
                  {sqlResult && (
                    <Card size="small">
                      {sqlResult.ok ? (
                        <>
                          <Space style={{ marginBottom: 8 }} wrap>
                            <Tag color="success">成功</Tag>
                            <Tag>耗时 {sqlResult.durationMs} ms</Tag>
                            {sqlResult.rowsAffected !== null && <Tag>影响 {sqlResult.rowsAffected} 行</Tag>}
                            <Tag>{sqlResult.rowCount} 行{sqlResult.truncated ? '（已截断至 500 行）' : ''}</Tag>
                          </Space>
                          {sqlResult.columns.length > 0 && (
                            <Table
                              size="small"
                              scroll={{ x: true }}
                              pagination={{ pageSize: 10, showSizeChanger: false }}
                              rowKey={(_, index) => String(index)}
                              dataSource={sqlResult.rows.map((row, i) => ({ __key: i, row }))}
                              columns={sqlResult.columns.map((col, idx) => ({
                                title: `${col.name} (${col.type})`,
                                render: (_: unknown, rec: { row: unknown[] }) => {
                                  const v = rec.row[idx];
                                  return v === null || v === undefined ? <Typography.Text type="secondary">NULL</Typography.Text> : String(v);
                                },
                              }))}
                            />
                          )}
                        </>
                      ) : (
                        <Alert
                          type="error"
                          showIcon
                          message={sqlResult.error?.message ?? '执行失败'}
                          description={sqlResult.error?.nativeCode ? `错误码 ${sqlResult.error.nativeCode}` : undefined}
                        />
                      )}
                    </Card>
                  )}
                </Space>
              ),
            },
            {
              key: 'terminal',
              label: '终端',
              children: (
                <Space direction="vertical" style={{ width: '100%' }}>
                  <Space wrap>
                    <Tag color={termConnected ? 'success' : 'default'}>{termConnected ? '已连接' : operable ? '未连接' : '不可用'}</Tag>
                    <Select size="small" style={{ width: 140 }} value={dbRole} onChange={(v) => setDbRole(v)} options={roleOptions} />
                    <Typography.Text type="secondary">输入命令后回车，输出显示在下方（简易终端）</Typography.Text>
                  </Space>
                  <pre className="terminal" style={{ maxHeight: 320, overflow: 'auto', margin: 0 }}>{termOutput || '（暂无输出）'}</pre>
                  <Space.Compact style={{ width: '100%' }}>
                    <Input
                      value={termInput}
                      disabled={!termConnected}
                      onChange={(e) => setTermInput(e.target.value)}
                      onPressEnter={sendTermInput}
                      placeholder={termConnected ? '输入命令，如 mysql --version' : '终端未连接'}
                    />
                    <Button type="primary" disabled={!termConnected} onClick={sendTermInput}>
                      发送
                    </Button>
                  </Space.Compact>
                  <Button
                    size="small"
                    disabled={!termConnected}
                    onClick={() => {
                      wsRef.current?.close();
                      wsRef.current = null;
                      setTermOutput('');
                    }}
                  >
                    清空并断开
                  </Button>
                </Space>
              ),
            },
            {
              key: 'files',
              label: '工作区文件',
              children: (
                <Space direction="vertical" style={{ width: '100%' }}>
                  <Button size="small" onClick={loadFiles}>
                    刷新
                  </Button>
                  <List
                    size="small"
                    locale={{ emptyText: '工作区暂无文件' }}
                    dataSource={files}
                    renderItem={(f) => (
                      <List.Item actions={[<Button key="dl" size="small" onClick={() => downloadFile(f.path)}>下载</Button>]}>
                        <Space>
                          <Typography.Text code>{f.path}</Typography.Text>
                          <Typography.Text type="secondary">{f.sizeBytes} 字节</Typography.Text>
                        </Space>
                      </List.Item>
                    )}
                  />
                </Space>
              ),
            },
            {
              key: 'er',
              label: 'ER 建模',
              children: (
                <Space direction="vertical" style={{ width: '100%' }}>
                  <Space wrap>
                    <Typography.Text type="secondary">当前版本 v{erVersion}{erLocked ? '（已锁定）' : ''}，模型 JSON：tables[].columns[]/indexes[]/foreignKeys[]</Typography.Text>
                  </Space>
                  <Input.TextArea
                    rows={12}
                    value={erModel}
                    disabled={erLocked}
                    onChange={(e) => setErModel(e.target.value)}
                    style={{ fontFamily: 'ui-monospace, SFMono-Regular, Menlo, monospace' }}
                  />
                  <Space wrap>
                    <Button type="primary" disabled={erLocked || !operable} onClick={saveErModel}>
                      保存模型
                    </Button>
                    <Button disabled={!operable} onClick={generateDdl}>
                      生成 DDL
                    </Button>
                    <Button disabled={erLocked || !operable} onClick={importFromSandbox}>
                      从沙箱反向导入
                    </Button>
                  </Space>
                  {erDdl && (
                    <Input.TextArea readOnly rows={12} value={erDdl} style={{ fontFamily: 'ui-monospace, SFMono-Regular, Menlo, monospace' }} />
                  )}
                </Space>
              ),
            },
            {
              key: 'topology',
              label: '拓扑视图',
              children: (
                <Descriptions size="small" column={1} bordered>
                  <Descriptions.Item label="拓扑类型">{attempt.task?.topology}</Descriptions.Item>
                  <Descriptions.Item label="数据库引擎">{attempt.task?.dbEngine}</Descriptions.Item>
                  <Descriptions.Item label="容器角色">
                    {attempt.containers.length === 0
                      ? '尚未创建'
                      : attempt.containers.map((c) => `${c.role}（${c.state}）`).join('，')}
                  </Descriptions.Item>
                  <Descriptions.Item label="容器控制">
                    {attempt.task?.topology === 'mysql-replication' || attempt.task?.topology === 'pg-replication' || attempt.task?.topology === 'single' ? (
                      <Space wrap>
                        {attempt.containers.map((c) => (
                          <Space key={c.role}>
                            <Tag>{c.role}</Tag>
                            <Button size="small" disabled={!operable} onClick={() => controlContainer(c.role, 'start')}>启动</Button>
                            <Button size="small" danger disabled={!operable} onClick={() => controlContainer(c.role, 'stop')}>停止</Button>
                          </Space>
                        ))}
                        {(attempt.task?.topology === 'mysql-replication' || attempt.task?.topology === 'pg-replication') && (
                          <Button
                            size="small"
                            disabled={!operable}
                            onClick={async () => {
                              try {
                                await postJson(`/api/v1/attempts/${attemptId}/rebuild-replica`, {});
                                message.success('已提交重建从库任务');
                              } catch (e) {
                                message.error(e instanceof Error ? e.message : '提交失败');
                              }
                            }}
                          >
                            重建从库
                          </Button>
                        )}
                      </Space>
                    ) : (
                      '当前拓扑不提供容器控制'
                    )}
                  </Descriptions.Item>
                </Descriptions>
              ),
            },
          ]}
        />
      </Card>

      {status === 'completed' && (
        <Card size="small">
          <Space>
            <Tag color="success">实验已完成 100%</Tag>
            <Button onClick={() => navigate('/records')}>查看完成记录</Button>
          </Space>
        </Card>
      )}
    </Space>
  );
}
