import { useState } from 'react';
import { Alert, App, Button, Space, Statistic, Table, Tag, Typography, Upload } from 'antd';
import { CloudUploadOutlined, PlayCircleOutlined } from '@ant-design/icons';
import { PageTitle } from '../components/Layout';

interface MyPackage {
  key: string;
  id: string;
  version: string;
  title: string;
  state: string;
  attempts: number;
  completionRate: string;
}

const packages: MyPackage[] = [
  { key: '1', id: 'backup-delete-no-where', version: '1.2.0', title: '误删订单后的恢复', state: '已发布', attempts: 128, completionRate: '89%' },
  { key: '2', id: 'backup-drop-table', version: '1.0.0', title: '误删表之后', state: '已发布', attempts: 64, completionRate: '82%' },
  { key: '3', id: 'rep-lag', version: '0.9.0', title: '从库延迟越来越大', state: '草稿', attempts: 0, completionRate: '—' },
];

export default function Publish() {
  const { message } = App.useApp();
  const [file, setFile] = useState<string | null>(null);
  const [checked, setChecked] = useState(false);
  const [trialed, setTrialed] = useState(false);

  return (
    <div className="fade-up">
      <PageTitle
        title="发布实验包"
        sub="任何注册用户都可以上传并发布自己的实验包；试运行完成度达到 100% 才能发布，发布后版本不可变。"
      />

      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1.2fr) minmax(0, 1fr)', gap: 16, alignItems: 'start' }}>
        <div className="panel">
          <div className="panel-head">
            <div className="panel-title">上传与试运行</div>
            <span className="dim" style={{ fontSize: 12 }}>原型演示：选择任意文件即可</span>
          </div>
          <div className="panel-body" style={{ display: 'grid', gap: 14 }}>
            <Upload.Dragger
              accept=".zip"
              maxCount={1}
              beforeUpload={(f) => {
                setFile(f.name);
                setChecked(false);
                setTrialed(false);
                return false;
              }}
              onRemove={() => {
                setFile(null);
                setChecked(false);
                setTrialed(false);
              }}
            >
              <p style={{ fontSize: 28, margin: 0, color: '#4c8dff' }}>
                <CloudUploadOutlined />
              </p>
              <p style={{ margin: '8px 0 4px', color: '#c7d8f2' }}>拖拽实验包 zip 到这里，或点击选择</p>
              <p className="dim" style={{ margin: 0, fontSize: 12 }}>
                结构：task.yaml + files/（init、seed、topology、injections、checks、solution）
              </p>
            </Upload.Dragger>

            {file && (
              <Alert
                type={checked ? 'success' : 'info'}
                showIcon
                message={`已选择：${file}`}
                description={
                  checked
                    ? '结构校验通过 · 静态检查通过（引用文件存在、faultId 已注册、镜像在白名单内、检查点 ≤ 50）'
                    : '待校验：点击“校验实验包”检查结构与引用'
                }
                action={
                  !checked ? (
                    <Button
                      size="small"
                      type="primary"
                      onClick={() => {
                        setChecked(true);
                        message.success('校验通过');
                      }}
                    >
                      校验实验包
                    </Button>
                  ) : undefined
                }
              />
            )}

            {trialed && (
              <div
                style={{
                  border: '1px solid rgba(52,211,153,0.4)',
                  background: 'rgba(52,211,153,0.06)',
                  borderRadius: 10,
                  padding: '12px 14px',
                }}
              >
                <div style={{ fontSize: 13, fontWeight: 600, color: '#6ee7b7' }}>试运行完成：完成度 100%</div>
                <div className="muted" style={{ fontSize: 12.5, marginTop: 6, lineHeight: 1.75 }}>
                  seed 0 · 3/3 检查点达成 · 用时 42 秒。满足发布门禁，可以发布。
                </div>
              </div>
            )}

            <Space>
              <Button
                icon={<PlayCircleOutlined />}
                disabled={!checked}
                onClick={() => {
                  setTrialed(true);
                  message.success('试运行完成：完成度 100%');
                }}
              >
                试运行
              </Button>
              <Button
                type="primary"
                disabled={!trialed}
                onClick={() => message.success('已发布 v1.0.0（原型演示）')}
              >
                发布
              </Button>
            </Space>
          </div>
        </div>

        <div style={{ display: 'grid', gap: 16 }}>
          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">我的实验统计</div>
            </div>
            <div className="panel-body" style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 10 }}>
              <div className="stat-tile">
                <div className="stat-label">总尝试次数</div>
                <Statistic value={192} valueStyle={{ fontSize: 20 }} />
              </div>
              <div className="stat-tile">
                <div className="stat-label">完成人数（100%）</div>
                <Statistic value={121} valueStyle={{ fontSize: 20 }} />
              </div>
              <div className="stat-tile">
                <div className="stat-label">平均完成度</div>
                <Statistic value={82} suffix="%" valueStyle={{ fontSize: 20 }} />
              </div>
              <div className="stat-tile">
                <div className="stat-label">最常未达成</div>
                <div style={{ fontSize: 13, marginTop: 8, color: '#fcd34d' }}>恢复后索引完整</div>
              </div>
            </div>
          </div>
        </div>
      </div>

      <div className="panel" style={{ marginTop: 16 }}>
        <div className="panel-head">
          <div className="panel-title">我的实验包</div>
        </div>
        <Table<MyPackage>
          rowKey="key"
          dataSource={packages}
          pagination={false}
          columns={[
            { title: '标识', dataIndex: 'id', render: (v: string) => <Typography.Text code>{v}</Typography.Text> },
            { title: '标题', dataIndex: 'title' },
            { title: '版本', dataIndex: 'version', width: 90 },
            {
              title: '状态',
              dataIndex: 'state',
              width: 100,
              render: (s: string) => <Tag color={s === '已发布' ? 'success' : 'default'}>{s}</Tag>,
            },
            { title: '尝试次数', dataIndex: 'attempts', width: 100 },
            { title: '完成率', dataIndex: 'completionRate', width: 90 },
          ]}
        />
      </div>
    </div>
  );
}
