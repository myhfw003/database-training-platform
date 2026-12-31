import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { BrowserRouter, NavLink, Navigate, Outlet, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { Button, Drawer, Result } from 'antd';
import {
  AppstoreOutlined,
  CloudUploadOutlined,
  DashboardOutlined,
  ExperimentOutlined,
  HistoryOutlined,
  LogoutOutlined,
  MenuOutlined,
  SettingOutlined,
  TeamOutlined,
} from '@ant-design/icons';
import { api, auth, type FeatureFlags, type UserDto } from './api';
import BrandMark from './components/BrandMark';
import LoginPage from './pages/Login';
import HomePage from './pages/Home';
import LabDetailPage from './pages/LabDetail';
import WorkspacePage from './pages/Workspace';
import RecordsPage from './pages/Records';
import RecordPage from './pages/RecordPage';
import PublishPage from './pages/Publish';
import { AdminLabsPage, AdminSettingsPage, AdminStatusPage, AdminUsersPage } from './pages/Admin';

const DEFAULT_FEATURES: FeatureFlags = { onboardingEnabled: true, studyGuideEnabled: true, reviewEnabled: true };
type AuthCtx = { user: UserDto | null; setUser: (u: UserDto | null) => void; features: FeatureFlags };
const AuthContext = createContext<AuthCtx>({ user: null, setUser: () => {}, features: DEFAULT_FEATURES });
export const useAuth = () => useContext(AuthContext);

const NAV_ITEMS = [
  { key: '/', label: '场景广场', icon: <AppstoreOutlined />, end: true },
  { key: '/records', label: '我的记录', icon: <HistoryOutlined /> },
  { key: '/publish', label: '发布实验包', icon: <CloudUploadOutlined /> },
];

const ADMIN_ITEMS = [
  { key: '/admin/users', label: '用户管理', icon: <TeamOutlined /> },
  { key: '/admin/settings', label: '平台配置', icon: <SettingOutlined /> },
  { key: '/admin/status', label: '系统状态', icon: <DashboardOutlined /> },
  { key: '/admin/labs', label: '实验包', icon: <ExperimentOutlined /> },
];

function NavLinks({ user, onNavigate }: { user: UserDto; onNavigate?: () => void }) {
  return (
    <nav style={{ flex: 1 }}>
      <div className="nav-group">
        <div className="nav-label">学习</div>
        {NAV_ITEMS.slice(0, 2).map((item) => (
          <NavLink
            key={item.key}
            to={item.key}
            end={item.end}
            className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}
            onClick={onNavigate}
          >
            {item.icon}
            <span>{item.label}</span>
          </NavLink>
        ))}
      </div>
      <div className="nav-group">
        <div className="nav-label">创作</div>
        {NAV_ITEMS.slice(2).map((item) => (
          <NavLink
            key={item.key}
            to={item.key}
            className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}
            onClick={onNavigate}
          >
            {item.icon}
            <span>{item.label}</span>
          </NavLink>
        ))}
      </div>
      {user.isAdmin && (
        <div className="nav-group">
          <div className="nav-label">管理</div>
          {ADMIN_ITEMS.map((item) => (
            <NavLink
              key={item.key}
              to={item.key}
              className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}
              onClick={onNavigate}
            >
              {item.icon}
              <span>{item.label}</span>
            </NavLink>
          ))}
        </div>
      )}
    </nav>
  );
}

function UserBox({ user, onLogout }: { user: UserDto; onLogout: () => void }) {
  return (
    <div className="sider-footer">
      <div className="user-box">
        <span className="avatar">{user.displayName.slice(0, 1)}</span>
        <div style={{ minWidth: 0, flex: 1 }}>
          <div className="name">{user.displayName}</div>
          <div className="role">
            @{user.username} · {user.isAdmin ? '管理员' : '普通用户'}
          </div>
        </div>
      </div>
      <button className="sider-logout" onClick={onLogout}>
        <LogoutOutlined /> 退出登录
      </button>
    </div>
  );
}

function Shell() {
  const { user, setUser } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const [menuOpen, setMenuOpen] = useState(false);

  useEffect(() => {
    setMenuOpen(false);
  }, [location.pathname]);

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
    <div className="app-shell">
      <aside className="app-sider">
        <NavLink to="/" className="brand" style={{ textDecoration: 'none' }}>
          <BrandMark />
          <div>
            <div className="brand-name">数据库训练平台</div>
            <div className="brand-sub">DATABASE LAB</div>
          </div>
        </NavLink>
        <NavLinks user={user} />
        <UserBox user={user} onLogout={logout} />
      </aside>

      <div className="app-main">
        <div className="mobile-bar">
          <Button type="text" icon={<MenuOutlined />} onClick={() => setMenuOpen(true)} />
          <div className="brand" style={{ padding: 0 }}>
            <BrandMark size={28} />
            <div className="brand-name">数据库训练平台</div>
          </div>
        </div>
        <div className="app-page">
          <Outlet />
        </div>
      </div>

      <Drawer
        placement="left"
        width={264}
        open={menuOpen}
        onClose={() => setMenuOpen(false)}
        closable={false}
        styles={{ body: { padding: '18px 14px', display: 'flex', flexDirection: 'column', minHeight: '100%' } }}
      >
        <NavLink to="/" className="brand" style={{ textDecoration: 'none' }} onClick={() => setMenuOpen(false)}>
          <BrandMark />
          <div>
            <div className="brand-name">数据库训练平台</div>
            <div className="brand-sub">DATABASE LAB</div>
          </div>
        </NavLink>
        <NavLinks user={user} onNavigate={() => setMenuOpen(false)} />
        <UserBox user={user} onLogout={logout} />
      </Drawer>
    </div>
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
  const [features, setFeatures] = useState<FeatureFlags>(DEFAULT_FEATURES);
  // 用户信息更新（如兴趣偏好）同步写回 localStorage，刷新后仍保留
  const setUser = useCallback((u: UserDto | null) => {
    if (u) auth.updateUser(u);
    setUserState(u);
  }, []);

  useEffect(() => {
    if (auth.accessToken && !auth.user) setUserState(null);
  }, []);

  // 引导类功能的全局开关（管理端可关闭）
  useEffect(() => {
    if (!user) return;
    let cancelled = false;
    api<FeatureFlags>('/api/v1/features')
      .then((f) => {
        if (!cancelled) setFeatures({ ...DEFAULT_FEATURES, ...f });
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [user]);

  const value = useMemo(() => ({ user, setUser, features }), [user, setUser, features]);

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
