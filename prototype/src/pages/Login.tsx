import { useState } from 'react';
import { App, Button, Form, Input, Segmented } from 'antd';
import { LockOutlined, UserOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { login } from '../auth';
import HeroDiagram from '../components/diagrams/HeroDiagram';

type Mode = '登录' | '注册';

export default function Login() {
  const navigate = useNavigate();
  const { message } = App.useApp();
  const [mode, setMode] = useState<Mode>('登录');
  const [form] = Form.useForm<{ username: string; password: string; confirm?: string }>();

  return (
    <div className="app-shell">
      <div className="login-wrap">
        <div className="login-brand">
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <span className="feature-chip">七个典型场景 · 随时进入</span>
            <span className="feature-chip">操作过程实时判定</span>
            <span className="feature-chip">故障案例直达实验</span>
          </div>
          <h1>
            不按课程学数据库，
            <br />
            按真实场景练一遍
          </h1>
          <p>
            备份还原、数据迁移、主从复制、性能排查、权限最小化……每个场景都是一次独立的数据库沙箱实操。
            你做每一步，平台就判定一步，完成度实时更新——不区分学生和老师，任何需要的人都能用。
          </p>
          <div style={{ marginTop: 22 }}>
            <HeroDiagram />
          </div>
        </div>

        <div className="login-card">
          <Segmented<Mode>
            block
            value={mode}
            onChange={(v) => {
              setMode(v);
              form.resetFields();
            }}
            options={['登录', '注册']}
            style={{ marginBottom: 20 }}
          />
          <div style={{ fontSize: 20, fontWeight: 700, marginBottom: 4 }}>
            {mode === '登录' ? '欢迎回来' : '创建账号'}
          </div>
          <div className="muted" style={{ fontSize: 13, marginBottom: 22 }}>
            原型环境：任意用户名，密码 <span className="mono" style={{ color: '#b9d2ff' }}>123456</span>
          </div>
          <Form
            form={form}
            layout="vertical"
            onFinish={(v: { username: string; password: string; confirm?: string }) => {
              if (v.password.length < 6) {
                message.error('密码至少 6 位');
                return;
              }
              if (mode === '注册' && v.confirm !== v.password) {
                message.error('两次输入的密码不一致');
                return;
              }
              if (mode === '登录' && v.password !== '123456') {
                message.error('密码错误（原型固定为 123456）');
                return;
              }
              login(v.username);
              message.success(mode === '注册' ? '注册成功，已自动登录' : '登录成功');
              navigate('/');
            }}
          >
            <Form.Item label="用户名" name="username" rules={[{ required: true, message: '请输入用户名' }]}>
              <Input size="large" prefix={<UserOutlined />} placeholder="3–32 位字母数字下划线" maxLength={32} />
            </Form.Item>
            <Form.Item label="密码" name="password" rules={[{ required: true, message: '请输入密码' }]}>
              <Input.Password size="large" prefix={<LockOutlined />} placeholder="至少 6 位" />
            </Form.Item>
            {mode === '注册' && (
              <Form.Item label="确认密码" name="confirm" rules={[{ required: true, message: '请再次输入密码' }]}>
                <Input.Password size="large" prefix={<LockOutlined />} placeholder="再次输入密码" />
              </Form.Item>
            )}
            <Button type="primary" size="large" htmlType="submit" block style={{ marginTop: 6 }}>
              {mode === '登录' ? '进入训练平台' : '注册并开始'}
            </Button>
          </Form>
          <div className="dim" style={{ fontSize: 12, marginTop: 18, lineHeight: 1.8 }}>
            开放注册，所有注册用户权限一致；沙箱按每次尝试隔离，所有操作记入审计。
          </div>
        </div>
      </div>
    </div>
  );
}
