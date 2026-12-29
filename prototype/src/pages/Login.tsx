import { Button, Card, Form, Input, Typography, message } from 'antd';
import { DatabaseOutlined, LockOutlined, UserOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { login } from '../auth';

export default function Login() {
  const navigate = useNavigate();

  return (
    <div
      style={{
        minHeight: '100vh',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        background: '#f0f3fa',
      }}
    >
      <Card style={{ width: 380 }} styles={{ body: { padding: 28 } }}>
        <div style={{ textAlign: 'center', marginBottom: 20 }}>
          <DatabaseOutlined style={{ fontSize: 32, color: '#2F54EB' }} />
          <Typography.Title level={4} style={{ marginTop: 8, marginBottom: 0 }}>
            数据库训练平台
          </Typography.Title>
          <Typography.Text type="secondary">原型 · 任意学号登录，密码 123456</Typography.Text>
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
            <Input prefix={<UserOutlined />} placeholder="如 20240102" />
          </Form.Item>
          <Form.Item label="密码" name="password" rules={[{ required: true, message: '请输入密码' }]}>
            <Input.Password prefix={<LockOutlined />} placeholder="123456" />
          </Form.Item>
          <Button type="primary" htmlType="submit" block>
            登录
          </Button>
        </Form>
      </Card>
    </div>
  );
}
