import { useState } from 'react';
import { App, Button, Form, InputNumber, Space, Switch, Table, Tag } from 'antd';
import { adminUsers, type UserRow } from '../mocks/data';
import { PageTitle } from '../components/Layout';

export default function Admin() {
  const { message } = App.useApp();
  const [users, setUsers] = useState<UserRow[]>(adminUsers);
  const [form] = Form.useForm<{ concurrency: number; customCheck: boolean }>();

  const toggle = (username: string) => {
    setUsers((prev) =>
      prev.map((u) =>
        u.username === username ? { ...u, status: u.status === '正常' ? '已禁用' : '正常' } : u
      )
    );
  };

  return (
    <div className="fade-up">
      <PageTitle title="管理后台" sub="原型演示：管理员负责用户管理、平台配置与系统状态；所有注册用户权限一致。" />

      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(160px, 1fr))', gap: 10, marginBottom: 16 }}>
        <div className="stat-tile">
          <div className="stat-label">平台健康</div>
          <div style={{ fontSize: 18, fontWeight: 600, color: '#34d399', marginTop: 4 }}>正常</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">活跃沙箱容器</div>
          <div className="stat-value">17</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">判定队列长度</div>
          <div className="stat-value">2</div>
        </div>
        <div className="stat-tile">
          <div className="stat-label">磁盘使用</div>
          <div className="stat-value">23%</div>
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1.4fr) minmax(0, 1fr)', gap: 16, alignItems: 'start' }}>
        <div className="panel">
          <div className="panel-head">
            <div className="panel-title">用户管理</div>
            <span className="dim" style={{ fontSize: 12 }}>
              开放注册 · 管理员仅可禁用/启用与重置密码
            </span>
          </div>
          <Table<UserRow>
            rowKey="username"
            dataSource={users}
            pagination={false}
            columns={[
              { title: '用户名', dataIndex: 'username' },
              { title: '注册时间', dataIndex: 'registeredAt', width: 120 },
              { title: '实验次数', dataIndex: 'attempts', width: 90 },
              {
                title: '状态',
                dataIndex: 'status',
                width: 90,
                render: (s: string) => <Tag color={s === '正常' ? 'success' : 'default'}>{s}</Tag>,
              },
              {
                title: '操作',
                width: 150,
                render: (_: unknown, r: UserRow) => (
                  <Space>
                    <Button size="small" danger={r.status === '正常'} onClick={() => toggle(r.username)}>
                      {r.status === '正常' ? '禁用' : '启用'}
                    </Button>
                    <Button size="small" type="link" onClick={() => message.success('已重置密码（原型演示）')}>
                      重置密码
                    </Button>
                  </Space>
                ),
              },
            ]}
          />
        </div>

        <div className="panel">
          <div className="panel-head">
            <div className="panel-title">平台配置</div>
          </div>
          <div className="panel-body">
            <Form
              form={form}
              layout="vertical"
              initialValues={{ concurrency: 5, customCheck: false }}
              onFinish={() => message.success('配置已保存（原型演示）')}
            >
              <Form.Item label="每 Worker 同时准备环境数" name="concurrency">
                <InputNumber min={1} max={20} style={{ width: '100%' }} />
              </Form.Item>
              <Form.Item
                label="允许实验包使用 customCheck"
                name="customCheck"
                valuePropName="checked"
                extra="默认关闭；开启后作者自定义校验脚本才可执行（超时 2 秒，非 root）"
              >
                <Switch />
              </Form.Item>
              <Form.Item label="镜像白名单">
                <Space wrap>
                  <Tag>mysql:8.4</Tag>
                  <Tag>postgres:18</Tag>
                  <Tag>dtp/toolbox:1.0</Tag>
                </Space>
              </Form.Item>
              <Button type="primary" htmlType="submit">
                保存配置
              </Button>
            </Form>
          </div>
        </div>
      </div>
    </div>
  );
}
