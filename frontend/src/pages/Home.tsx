import { useEffect, useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { App, Badge, Button, Card, Checkbox, Col, Empty, Input, Modal, Row, Select, Space, Spin, Tag, Typography } from 'antd';
import { api, difficultyText, putJson, type CaseEntry, type Scenario, type TaskCard, type UserDto } from '../api';
import { useAuth } from '../App';

const ENGINE_OPTIONS = [
  { value: 'all', label: '全部数据库' },
  { value: 'mysql', label: 'MySQL' },
  { value: 'postgresql', label: 'PostgreSQL' },
];
const DIFFICULTY_OPTIONS = [
  { value: 'all', label: '全部难度' },
  { value: 1, label: '难度 1 · 入门' },
  { value: 2, label: '难度 2 · 基础' },
  { value: 3, label: '难度 3 · 进阶' },
  { value: 4, label: '难度 4 · 挑战' },
  { value: 5, label: '难度 5 · 专家' },
];

export default function HomePage() {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const { user, setUser } = useAuth();
  const [scenarios, setScenarios] = useState<Scenario[]>([]);
  const [tasks, setTasks] = useState<TaskCard[]>([]);
  const [cases, setCases] = useState<CaseEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [activeScenario, setActiveScenario] = useState<string | null>(null);
  const [keyword, setKeyword] = useState('');
  const [engineFilter, setEngineFilter] = useState<string>('all');
  const [difficultyFilter, setDifficultyFilter] = useState<number | 'all'>('all');
  const [interestsOpen, setInterestsOpen] = useState(false);
  const [interestDraft, setInterestDraft] = useState<string[]>([]);
  const [savingInterests, setSavingInterests] = useState(false);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const [s, t, c] = await Promise.all([
          api<Scenario[]>('/api/v1/scenarios'),
          api<TaskCard[]>('/api/v1/tasks'),
          api<CaseEntry[]>('/api/v1/cases'),
        ]);
        if (!cancelled) {
          setScenarios(s);
          setTasks(t);
          setCases(c);
        }
      } catch (e) {
        if (!cancelled) message.error(e instanceof Error ? e.message : '加载失败');
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [message]);

  // 首次登录引导（F-01-04）：无兴趣偏好且本次会话未跳过时弹出，仅影响场景排序
  useEffect(() => {
    if (!user || loading) return;
    if (user.interests.length > 0) return;
    if (sessionStorage.getItem('dtp-interest-prompt-dismissed') === '1') return;
    setInterestDraft([]);
    setInterestsOpen(true);
  }, [user, loading]);

  const visibleTasks = useMemo(() => {
    const kw = keyword.trim().toLowerCase();
    return tasks.filter((t) => {
      if (activeScenario && t.scenario.slug !== activeScenario) return false;
      if (engineFilter !== 'all' && t.dbEngine !== engineFilter && t.dbEngine !== 'both') return false;
      if (difficultyFilter !== 'all' && t.difficulty !== difficultyFilter) return false;
      if (!kw) return true;
      return (
        t.title.toLowerCase().includes(kw) ||
        t.summary.toLowerCase().includes(kw) ||
        t.tags.some((tag) => tag.toLowerCase().includes(kw))
      );
    });
  }, [tasks, activeScenario, keyword, engineFilter, difficultyFilter]);

  const saveInterests = async (values: string[]) => {
    setSavingInterests(true);
    try {
      const updated = await putJson<UserDto>('/api/v1/auth/interests', { interests: values });
      setUser(updated);
      setInterestsOpen(false);
      const s = await api<Scenario[]>('/api/v1/scenarios');
      setScenarios(s);
      message.success(values.length > 0 ? '已按兴趣调整场景顺序' : '已保存偏好');
    } catch (e) {
      message.error(e instanceof Error ? e.message : '保存失败');
    } finally {
      setSavingInterests(false);
    }
  };

  const skipInterests = () => {
    sessionStorage.setItem('dtp-interest-prompt-dismissed', '1');
    setInterestsOpen(false);
  };

  if (loading) {
    return (
      <div style={{ display: 'grid', placeItems: 'center', minHeight: 320 }}>
        <Spin />
      </div>
    );
  }

  return (
    <Space direction="vertical" size={24} style={{ width: '100%' }}>
      <div>
        <Typography.Title level={3} style={{ marginBottom: 4 }}>
          今天想练点什么？
        </Typography.Title>
        <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
          七个典型场景，每个场景下都有可以随时进入的实操实验；操作过程中实时计算完成度。
        </Typography.Paragraph>
        <Typography.Link
          style={{ fontSize: 12 }}
          onClick={() => {
            setInterestDraft(user?.interests ?? []);
            setInterestsOpen(true);
          }}
        >
          调整兴趣偏好（影响场景排序）
        </Typography.Link>
      </div>

      <Row gutter={[16, 16]}>
        {scenarios.map((s) => (
          <Col key={s.slug} xs={12} md={8} lg={6} xxl={6}>
            <Badge count={s.myCompletedCount} size="small" color="#52c41a" title={`已完成 ${s.myCompletedCount} 个`}>
              <Card
                hoverable
                size="small"
                onClick={() => setActiveScenario(activeScenario === s.slug ? null : s.slug)}
                style={activeScenario === s.slug ? { borderColor: '#4c8dff', width: '100%' } : { width: '100%' }}
              >
                <Typography.Text strong>{s.name}</Typography.Text>
                <div style={{ marginTop: 4, minHeight: 40, color: 'rgba(255,255,255,0.55)', fontSize: 12 }}>{s.description}</div>
                <Space size={8}>
                  <Tag>{s.labCount} 个实验</Tag>
                  {s.myCompletedCount > 0 && <Tag color="success">已完成 {s.myCompletedCount}</Tag>}
                </Space>
              </Card>
            </Badge>
          </Col>
        ))}
      </Row>

      <Card
        size="small"
        title="故障案例入口"
        extra={
          <Space>
            <Input.Search
              allowClear
              placeholder="搜索实验、标签"
              style={{ width: 240 }}
              value={keyword}
              onChange={(e) => setKeyword(e.target.value)}
            />
            {activeScenario && (
              <Tag closable onClose={() => setActiveScenario(null)} color="blue">
                {scenarios.find((s) => s.slug === activeScenario)?.name ?? activeScenario}
              </Tag>
            )}
          </Space>
        }
      >
        <Row gutter={[12, 12]}>
          {cases.map((c) => (
            <Col key={c.slug} xs={24} md={12} xl={8}>
              <Card size="small" hoverable onClick={() => navigate(`/tasks/${c.taskSlug}`)}>
                <Space direction="vertical" size={4} style={{ width: '100%' }}>
                  <Space>
                    <Typography.Text strong>{c.title}</Typography.Text>
                    <Tag color="volcano">{difficultyText(c.difficulty)}</Tag>
                  </Space>
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {c.symptom}
                  </Typography.Text>
                  <Tag>{c.scenario.name}</Tag>
                </Space>
              </Card>
            </Col>
          ))}
        </Row>
      </Card>

      <div>
        <Space style={{ width: '100%', justifyContent: 'space-between' }} wrap>
          <Typography.Title level={4} style={{ margin: 0 }}>
            实验列表
          </Typography.Title>
          <Space wrap>
            <Select size="small" style={{ width: 140 }} value={engineFilter} onChange={setEngineFilter} options={ENGINE_OPTIONS} />
            <Select size="small" style={{ width: 150 }} value={difficultyFilter} onChange={setDifficultyFilter} options={DIFFICULTY_OPTIONS} />
            {(engineFilter !== 'all' || difficultyFilter !== 'all') && (
              <Button
                size="small"
                onClick={() => {
                  setEngineFilter('all');
                  setDifficultyFilter('all');
                }}
              >
                清除筛选
              </Button>
            )}
          </Space>
        </Space>
        {visibleTasks.length === 0 ? (
          <Empty description="没有匹配的实验" />
        ) : (
          <Row gutter={[16, 16]}>
            {visibleTasks.map((t) => (
              <Col key={t.slug} xs={24} md={12} xl={8}>
                <Card
                  hoverable
                  onClick={() => navigate(`/tasks/${t.slug}`)}
                  title={
                    <Space>
                      <span>{t.title}</span>
                      <Tag>{t.scenario.name}</Tag>
                    </Space>
                  }
                  extra={<Tag color="blue">{difficultyText(t.difficulty)}</Tag>}
                >
                  <Typography.Paragraph type="secondary" ellipsis={{ rows: 2 }} style={{ minHeight: 44 }}>
                    {t.summary}
                  </Typography.Paragraph>
                  <Space wrap size={6}>
                    <Tag>{t.dbEngine === 'both' ? 'MySQL / PostgreSQL' : t.dbEngine}</Tag>
                    <Tag>约 {t.estimatedMinutes} 分钟</Tag>
                    <Tag>{t.topology}</Tag>
                    {t.my.state === 'completed' && <Tag color="success">已完成 100%</Tag>}
                    {t.my.state === 'in_progress' && <Tag color="processing">进行中 {t.my.completion}%</Tag>}
                  </Space>
                </Card>
              </Col>
            ))}
          </Row>
        )}
      </div>

      <Typography.Paragraph type="secondary" style={{ textAlign: 'center' }}>
        <Link to="/records">查看我的全部记录</Link>
      </Typography.Paragraph>

      <Modal
        open={interestsOpen}
        title="选择你感兴趣的领域"
        onCancel={skipInterests}
        maskClosable={false}
        footer={
          <Space>
            <Button onClick={skipInterests} disabled={savingInterests}>
              跳过
            </Button>
            <Button type="primary" loading={savingInterests} onClick={() => void saveInterests(interestDraft)}>
              保存偏好
            </Button>
          </Space>
        }
      >
        <Typography.Paragraph type="secondary">
          可多选，也可以跳过。该偏好只用于把对应场景排在首页前面，不影响任何权限与实验内容。
        </Typography.Paragraph>
        <Checkbox.Group
          value={interestDraft}
          onChange={(vals) => setInterestDraft(vals as string[])}
          style={{ display: 'grid', gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: 8 }}
          options={scenarios.map((s) => ({ label: `${s.name}（${s.description}）`, value: s.slug }))}
        />
      </Modal>
    </Space>
  );
}
