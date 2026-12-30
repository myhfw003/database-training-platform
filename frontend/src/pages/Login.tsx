import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { App, Button, Card, Divider, Form, Input, Segmented, Space, Tag, Typography } from 'antd';
import { api, auth, type TokenResponse } from '../api';
import { useAuth } from '../App';

type Mode = 'login' | 'register';
type QuickAccount = { username: string; displayName: string; role: 'admin' | 'user'; description: string };

export default function LoginPage() {
  const { message } = App.useApp();
  const { setUser } = useAuth();
  const navigate = useNavigate();
  const [mode, setMode] = useState<Mode>('login');
  const [submitting, setSubmitting] = useState(false);
  const [quickAccounts, setQuickAccounts] = useState<QuickAccount[]>([]);
  const [form] = Form.useForm();

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const accounts = await api<QuickAccount[]>('/api/v1/auth/quick-login/accounts');
        if (!cancelled) setQuickAccounts(Array.isArray(accounts) ? accounts : []);
      } catch {
        if (!cancelled) setQuickAccounts([]);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  const quickLogin = async (username: string) => {
    setSubmitting(true);
    try {
      const resp = await api<TokenResponse>('/api/v1/auth/quick-login', {
        method: 'POST',
        body: JSON.stringify({ username }),
      });
      auth.save(resp);
      setUser(resp.user);
      message.success(`已使用 ${resp.user.displayName}（${resp.user.username}）登录`);
      navigate('/');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '快捷登录失败');
    } finally {
      setSubmitting(false);
    }
  };

  const submit = async (values: { username: string; password: string; displayName?: string }) => {
    setSubmitting(true);
    try {
      const path = mode === 'login' ? '/api/v1/auth/login' : '/api/v1/auth/register';
      const body =
        mode === 'login'
          ? { username: values.username, password: values.password }
          : { username: values.username, password: values.password, displayName: values.displayName };
      const resp = await api<TokenResponse>(path, { method: 'POST', body: JSON.stringify(body) });
      auth.save(resp);
      setUser(resp.user);
      message.success(mode === 'login' ? '登录成功' : '注册成功，已自动登录');
      navigate('/');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '操作失败');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div style={{ minHeight: '100vh', display: 'grid', placeItems: 'center', padding: 24, background: 'radial-gradient(1000px 500px at 50% -10%, #13284d 0%, #070d1a 60%)' }}>
      <Card style={{ width: 400 }} title="数据库训练平台">
        <Typography.Paragraph type="secondary" style={{ marginBottom: 16 }}>
          按典型场景动手练数据库：设计、造数、备份还原、迁移、性能、安全、主从复制。
        </Typography.Paragraph>
        <Segmented
          block
          value={mode}
          onChange={(v) => {
            setMode(v as Mode);
            form.resetFields();
          }}
          options={[
            { label: '登录', value: 'login' },
            { label: '注册', value: 'register' },
          ]}
          style={{ marginBottom: 16 }}
        />
        <Form form={form} layout="vertical" onFinish={submit} requiredMark={false}>
          <Form.Item
            name="username"
            label="用户名"
            rules={[
              { required: true, message: '请输入用户名' },
              { pattern: /^[A-Za-z0-9_]{3,32}$/, message: '3–32 位字母、数字或下划线' },
            ]}
          >
            <Input autoComplete="username" placeholder="3–32 位字母、数字或下划线" />
          </Form.Item>
          {mode === 'register' && (
            <Form.Item name="displayName" label="展示名（可选）" rules={[{ max: 32, message: '最多 32 位' }]}>
              <Input placeholder="默认与用户名相同" />
            </Form.Item>
          )}
          <Form.Item
            name="password"
            label="密码"
            rules={[
              { required: true, message: '请输入密码' },
              { min: 8, message: '密码至少 8 位' },
            ]}
          >
            <Input.Password autoComplete={mode === 'login' ? 'current-password' : 'new-password'} placeholder="至少 8 位" />
          </Form.Item>
          <Button type="primary" htmlType="submit" block loading={submitting}>
            {mode === 'login' ? '登录' : '注册并登录'}
          </Button>
        </Form>
        {quickAccounts.length > 0 && (
          <>
            <Divider plain style={{ margin: '18px 0 12px' }}>
              <Typography.Text type="secondary">快捷登录（内网公测）</Typography.Text>
            </Divider>
            <Space direction="vertical" style={{ width: '100%' }} size={8}>
              {quickAccounts.map((acc) => (
                <Button
                  key={acc.username}
                  block
                  disabled={submitting}
                  onClick={() => void quickLogin(acc.username)}
                  style={{ height: 'auto', padding: '8px 12px', textAlign: 'left' }}
                >
                  <Space direction="vertical" size={0} style={{ width: '100%', textAlign: 'left' }}>
                    <Space size={8}>
                      <Tag color={acc.role === 'admin' ? 'gold' : 'blue'} style={{ marginRight: 0 }}>
                        {acc.role === 'admin' ? '管理员' : '普通用户'}
                      </Tag>
                      <Typography.Text strong>{acc.displayName}</Typography.Text>
                      <Typography.Text type="secondary">@{acc.username}</Typography.Text>
                    </Space>
                    <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                      {acc.description} · 点击直接登录
                    </Typography.Text>
                  </Space>
                </Button>
              ))}
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                快捷登录由 DTP_QUICK_LOGIN 开关控制（.env 中 QUICK_LOGIN_ENABLED），正式环境请关闭。
              </Typography.Text>
            </Space>
          </>
        )}
      </Card>
    </div>
  );
}
