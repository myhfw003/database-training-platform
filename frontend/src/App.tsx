import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { BrowserRouter, Link, Navigate, Outlet, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { Avatar, Button, Layout, Menu, Result, Space, Tag, Typography } from 'antd';
import { LogoutOutlined, RocketOutlined } from '@ant-design/icons';
import { api, auth, type UserDto } from './api';
import LoginPage from './pages/Login';
import HomePage from './pages/Home';
import LabDetailPage from './pages/LabDetail';
import WorkspacePage from './pages/Workspace';
import RecordsPage from './pages/Records';
import RecordPage from './pages/RecordPage';
import PublishPage from './pages/Publish';
import { AdminLabsPage, AdminSettingsPage, AdminStatusPage, AdminUsersPage } from './pages/Admin';

type AuthCtx = { user: UserDto | null; setUser: (u: UserDto | null) => void };
const AuthContext = createContext<AuthCtx>({ user: null, setUser: () => {} });
export const useAuth = () => useContext(AuthContext);

function Shell() {
  const { user, setUser } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const selected = location.pathname.startsWith('/records')
    ? '/records'
    : location.pathname.startsWith('/publish')
      ? '/publish'
      : location.pathname.startsWith('/admin')
        ? location.pathname
        : '/';

  const logout = async () => {
    try {
      await api('/api/v1/auth/logout', { method: 'POST' });
    } catch {
      // 忽略退出失败
    }
    auth.clear();
    setUser(null);
    navigate('/login');
  };

  if (!user) return <Navigate to="/login" replace />;

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <Layout.Header style={{ display: 'flex', alignItems: 'center', gap: 24, paddingInline: 24 }}>
        <Link to="/" style={{ color: '#fff', fontWeight: 600, fontSize: 16, whiteSpace: 'nowrap' }}>
          <RocketOutlined /> 数据库训练平台
        </Link>
        <Menu
          mode="horizontal"
          theme="dark"
          selectedKeys={[selected]}
          style={{ flex: 1, minWidth: 0, background: 'transparent' }}
          items={[
            { key: '/', label: <Link to="/">场景广场</Link> },
            { key: '/records', label: <Link to="/records">我的记录</Link> },
            { key: '/publish', label: <Link to="/publish">发布实验包</Link> },
            ...(user.isAdmin
              ? [
                  { key: '/admin/users', label: <Link to="/admin/users">用户管理</Link> },
                  { key: '/admin/settings', label: <Link to="/admin/settings">平台配置</Link> },
                  { key: '/admin/status', label: <Link to="/admin/status">系统状态</Link> },
                  { key: '/admin/labs', label: <Link to="/admin/labs">实验包</Link> },
                ]
              : []),
          ]}
        />
        <Space>
          <Tag color="blue">{user.isAdmin ? '管理员' : '用户'}</Tag>
          <Avatar size="small">{user.displayName.slice(0, 1)}</Avatar>
          <Typography.Text>{user.displayName}</Typography.Text>
          <Button size="small" icon={<LogoutOutlined />} onClick={logout}>
            退出
          </Button>
        </Space>
      </Layout.Header>
      <Layout.Content style={{ padding: 24, maxWidth: 1360, width: '100%', margin: '0 auto' }}>
        <Outlet />
      </Layout.Content>
    </Layout>
  );
}

function AdminOnly({ children }: { children: React.ReactNode }) {
  const { user } = useAuth();
  if (!user?.isAdmin) {
    return <Result status="403" title="403" subTitle="该页面仅管理员可访问" />;
  }
  return <>{children}</>;
}

export default function App() {
  const [user, setUserState] = useState<UserDto | null>(auth.user);
  // 用户信息更新（如兴趣偏好）同步写回 localStorage，刷新后仍保留
  const setUser = useCallback((u: UserDto | null) => {
    if (u) auth.updateUser(u);
    setUserState(u);
  }, []);

  useEffect(() => {
    if (auth.accessToken && !auth.user) setUserState(null);
  }, []);

  const value = useMemo(() => ({ user, setUser }), [user, setUser]);

  return (
    <AuthContext.Provider value={value}>
      <BrowserRouter>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route element={<Shell />}>
            <Route path="/" element={<HomePage />} />
            <Route path="/tasks/:slug" element={<LabDetailPage />} />
            <Route path="/attempts/:id" element={<WorkspacePage />} />
            <Route path="/workspace/:attemptId/record" element={<RecordPage />} />
            <Route path="/records" element={<RecordsPage />} />
            <Route path="/publish" element={<PublishPage />} />
            <Route path="/admin/users" element={<AdminOnly><AdminUsersPage /></AdminOnly>} />
            <Route path="/admin/settings" element={<AdminOnly><AdminSettingsPage /></AdminOnly>} />
            <Route path="/admin/status" element={<AdminOnly><AdminStatusPage /></AdminOnly>} />
            <Route path="/admin/labs" element={<AdminOnly><AdminLabsPage /></AdminOnly>} />
          </Route>
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </BrowserRouter>
    </AuthContext.Provider>
  );
}
