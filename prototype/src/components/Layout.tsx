import type { ReactNode } from 'react';
import { Layout, Menu, Space, Typography, Button, Tag } from 'antd';
import {
  AppstoreOutlined,
  HistoryOutlined,
  CloudUploadOutlined,
  SettingOutlined,
  LogoutOutlined,
} from '@ant-design/icons';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import { getUser, logout } from '../auth';

const { Sider, Content } = Layout;

function BrandMark() {
  return (
    <svg width="30" height="30" viewBox="0 0 32 32" fill="none" aria-hidden>
      <rect x="2" y="2" width="28" height="28" rx="8" fill="rgba(76,141,255,0.14)" stroke="#2c4a7c" />
      <ellipse cx="16" cy="11" rx="8" ry="3" fill="#4c8dff" fillOpacity="0.85" />
      <path d="M8 11v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6" fill="none" stroke="#8fb8ff" strokeWidth="1.6" />
      <path d="M8 17v5c0 1.7 3.6 3 8 3s8-1.3 8-3v-5" fill="none" stroke="#8fb8ff" strokeWidth="1.6" opacity="0.7" />
    </svg>
  );
}

const NAV = [
  { key: '/', icon: <AppstoreOutlined />, label: '场景广场' },
  { key: '/me/records', icon: <HistoryOutlined />, label: '我的记录' },
  { key: '/publish', icon: <CloudUploadOutlined />, label: '发布实验' },
  { key: '/admin', icon: <SettingOutlined />, label: '管理' },
];

export default function AppLayout() {
  const navigate = useNavigate();
  const location = useLocation();
  const selected =
    location.pathname.startsWith('/me') || location.pathname.startsWith('/workspace')
      ? '/me/records'
      : location.pathname.startsWith('/publish')
        ? '/publish'
        : location.pathname.startsWith('/admin')
          ? '/admin'
          : '/';
  const user = getUser() ?? '';

  return (
    <Layout className="app-shell" hasSider style={{ minHeight: '100vh' }}>
      <Sider
        width={216}
        style={{
          background: 'rgba(9,16,31,0.92)',
          borderRight: '1px solid var(--line-soft)',
          position: 'sticky',
          top: 0,
          height: '100vh',
          display: 'flex',
          flexDirection: 'column',
        }}
      >
        <div style={{ padding: '20px 18px 16px', display: 'flex', alignItems: 'center', gap: 10 }}>
          <BrandMark />
          <div>
            <div style={{ fontSize: 15, fontWeight: 700, letterSpacing: '0.02em' }}>数据库训练平台</div>
            <div className="mono" style={{ fontSize: 10.5, color: 'var(--dim)', marginTop: 2 }}>
              DTP · 实操沙箱原型
            </div>
          </div>
        </div>
        <Menu
          mode="inline"
          theme="dark"
          selectedKeys={[selected]}
          style={{ background: 'transparent', borderInlineEnd: 'none', padding: '0 10px' }}
          items={NAV}
          onClick={(e) => navigate(e.key)}
        />
        <div style={{ marginTop: 'auto', padding: 14, borderTop: '1px solid var(--line-soft)' }}>
          <Space direction="vertical" size={8} style={{ width: '100%' }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
              <div
                style={{
                  width: 30,
                  height: 30,
                  borderRadius: '50%',
                  background: 'rgba(76,141,255,0.16)',
                  border: '1px solid #2c4a7c',
                  display: 'grid',
                  placeItems: 'center',
                  fontSize: 12,
                  color: '#9fc2ff',
                }}
              >
                {user.slice(-2)}
              </div>
              <div>
                <div style={{ fontSize: 13, fontWeight: 600 }}>{user}</div>
                <div style={{ fontSize: 11, color: 'var(--dim)' }}>
                  <Tag style={{ marginInlineEnd: 0, fontSize: 10, lineHeight: '16px', paddingInline: 4 }} bordered={false}>
                    注册用户
                  </Tag>
                </div>
              </div>
            </div>
            <Button
              type="text"
              size="small"
              icon={<LogoutOutlined />}
              style={{ color: 'var(--muted)', paddingLeft: 0 }}
              onClick={() => {
                logout();
                navigate('/login');
              }}
            >
              退出登录
            </Button>
          </Space>
        </div>
      </Sider>

      <Content style={{ minWidth: 0 }}>
        <div style={{ maxWidth: 1240, margin: '0 auto', padding: '26px 32px 56px' }}>
          <Outlet />
        </div>
      </Content>
    </Layout>
  );
}

export function PageTitle({ title, sub, right }: { title: string; sub?: string; right?: ReactNode }) {
  return (
    <div style={{ display: 'flex', alignItems: 'flex-end', justifyContent: 'space-between', marginBottom: 18, gap: 16 }}>
      <div>
        <Typography.Title level={3} style={{ margin: 0, fontSize: 22, letterSpacing: '0.01em' }}>
          {title}
        </Typography.Title>
        {sub && (
          <div className="muted" style={{ fontSize: 13, marginTop: 6 }}>
            {sub}
          </div>
        )}
      </div>
      {right}
    </div>
  );
}
