import { Button, Form, Input, message } from 'antd';
import { LockOutlined, UserOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { login } from '../auth';
import HeroDiagram from '../components/diagrams/HeroDiagram';

export default function Login() {
  const navigate = useNavigate();

  return (
    <div className="app-shell">
      <div className="login-wrap">
        <div className="login-brand">
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <span className="feature-chip">故障注入沙箱</span>
            <span className="feature-chip">自动校验与评分</span>
            <span className="feature-chip">主从复制 · 数据迁移</span>
          </div>
          <h1>在真实的数据库里，<br />把每一次误操作演练一遍</h1>
          <p>
            七个常见企业场景：ER 设计、模拟数据、备份还原、数据迁移、性能优化、权限安全、主从复制。
            每次任务都在独立的数据库沙箱中进行，平台逐项校验你的操作结果。
          </p>
          <div style={{ marginTop: 22 }}>
            <HeroDiagram />
          </div>
        </div>

        <div className="login-card">
          <div style={{ fontSize: 20, fontWeight: 700, marginBottom: 4 }}>登录</div>
          <div className="muted" style={{ fontSize: 13, marginBottom: 22 }}>
            原型环境：任意学号，密码 <span className="mono" style={{ color: '#b9d2ff' }}>123456</span>
          </div>
          <Form
            layout="vertical"
            onFinish={(v: { username: string; password: string }) => {
              if (v.password !== '123456') {
                message.error('密码错误（原型固定为 123456）');
                return;
              }
              login(v.username);
              navigate('/courses');
            }}
          >
            <Form.Item label="学号" name="username" rules={[{ required: true, message: '请输入学号' }]}>
              <Input size="large" prefix={<UserOutlined />} placeholder="如 20240102" />
            </Form.Item>
            <Form.Item label="密码" name="password" rules={[{ required: true, message: '请输入密码' }]}>
              <Input.Password size="large" prefix={<LockOutlined />} placeholder="123456" />
            </Form.Item>
            <Button type="primary" size="large" htmlType="submit" block style={{ marginTop: 6 }}>
              进入训练平台
            </Button>
          </Form>
          <div className="dim" style={{ fontSize: 12, marginTop: 18, lineHeight: 1.8 }}>
            沙箱按任务尝试隔离，提交后自动评分；所有命令与 SQL 都会记入操作审计。
          </div>
        </div>
      </div>
    </div>
  );
}
