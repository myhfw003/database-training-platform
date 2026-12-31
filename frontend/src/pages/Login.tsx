import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { App, Button, Divider, Form, Input, Segmented, Tag, Typography } from 'antd';
import { DeploymentUnitOutlined, SafetyCertificateOutlined, ThunderboltOutlined } from '@ant-design/icons';
import { api, auth, type TokenResponse } from '../api';
import { useAuth } from '../App';
import BrandMark from '../components/BrandMark';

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
    <div className="login-page">
      <section className="login-brand">
        <BrandMark size={46} />
        <h1>数据库训练平台</h1>
        <p className="lead">
          按典型场景动手练数据库：表结构设计、数据生成、备份还原、迁移、性能优化、安全审计与主从复制。
          每个实验都运行在独立沙箱中，操作过程实时计算完成度。
        </p>
        <div className="login-features">
          <div className="login-feature">
            <ThunderboltOutlined />
            <span>
              <strong>实时完成度</strong>：每一条 SQL 与终端操作都会触发判定，检查点达成情况即时反馈。
            </span>
          </div>
          <div className="login-feature">
            <DeploymentUnitOutlined />
            <span>
              <strong>独立沙箱环境</strong>：MySQL / PostgreSQL 容器按实验隔离，故障注入与恢复演练可反复练习。
            </span>
          </div>
          <div className="login-feature">
            <SafetyCertificateOutlined />
            <span>
              <strong>完整操作审计</strong>：SQL、终端命令与 ER 模型自动记录，结束后可回看每一步与用时。
            </span>
          </div>
        </div>
      </section>

      <section className="login-panel">
        <div className="login-card">
          <h2>{mode === 'login' ? '登录' : '注册账号'}</h2>
          <p className="sub">
            {mode === 'login' ? '使用用户名和密码进入训练平台' : '注册后即可进入全部已发布实验'}
          </p>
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
            style={{ marginBottom: 18 }}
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
            <Button type="primary" htmlType="submit" block loading={submitting} style={{ height: 38 }}>
              {mode === 'login' ? '登录' : '注册并登录'}
            </Button>
          </Form>

          {quickAccounts.length > 0 && (
            <>
              <Divider plain style={{ margin: '20px 0 14px' }}>
                <Typography.Text type="secondary">快捷登录（开发/测试）</Typography.Text>
              </Divider>
              <div className="quick-accounts">
                {quickAccounts.map((acc) => (
                  <button
                    key={acc.username}
                    className={`quick-account${acc.role === 'admin' ? ' full' : ''}`}
                    disabled={submitting}
                    onClick={() => void quickLogin(acc.username)}
                  >
                    <div className="row">
                      <Tag color={acc.role === 'admin' ? 'gold' : 'cyan'} style={{ marginRight: 0 }}>
                        {acc.role === 'admin' ? '管理员' : '普通用户'}
                      </Tag>
                      <span className="name">{acc.displayName}</span>
                      <span className="login">@{acc.username}</span>
                    </div>
                    <div className="desc">{acc.description}</div>
                  </button>
                ))}
              </div>
              <Typography.Text type="secondary" style={{ fontSize: 11.5, display: 'block', marginTop: 10 }}>
                测试账号由 QUICK_LOGIN_ENABLED 开关控制，点击即可登录；正式环境务必关闭。
              </Typography.Text>
            </>
          )}
        </div>
      </section>
    </div>
  );
}
