import { Layout, Menu, Space, Typography, Button, Tag } from 'antd';
import { DatabaseOutlined, LogoutOutlined } from '@ant-design/icons';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import { getUser, logout } from '../auth';

const { Header, Content } = Layout;

export default function AppLayout() {
  const navigate = useNavigate();
  const location = useLocation();
  const selected = location.pathname.startsWith('/teacher') ? '/teacher/grades' : '/courses';

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <Header
        style={{
          display: 'flex',
          alignItems: 'center',
          gap: 24,
          background: '#fff',
          borderBottom: '1px solid #e8e8e8',
          paddingInline: 24,
        }}
      >
        <Space>
          <DatabaseOutlined style={{ color: '#2F54EB', fontSize: 20 }} />
          <Typography.Text strong style={{ fontSize: 16 }}>
            数据库训练平台
          </Typography.Text>
          <Tag color="blue">原型</Tag>
        </Space>
        <Menu
          mode="horizontal"
          style={{ flex: 1, borderBottom: 'none' }}
          selectedKeys={[selected]}
          items={[
            { key: '/courses', label: '我的课程' },
            { key: '/teacher/grades', label: '教师成绩表（演示）' },
          ]}
          onClick={(e) => navigate(e.key)}
        />
        <Space>
          <Typography.Text type="secondary">{getUser()}</Typography.Text>
          <Button
            type="text"
            icon={<LogoutOutlined />}
            onClick={() => {
              logout();
              navigate('/login');
            }}
          >
            退出
          </Button>
        </Space>
      </Header>
      <Content style={{ maxWidth: 1200, width: '100%', margin: '0 auto', padding: '20px 24px 40px' }}>
        <Outlet />
      </Content>
    </Layout>
  );
}
