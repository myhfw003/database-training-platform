import { useEffect, useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { App, Badge, Card, Col, Empty, Input, Row, Space, Spin, Tag, Typography } from 'antd';
import { api, difficultyText, type CaseEntry, type Scenario, type TaskCard } from '../api';

export default function HomePage() {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [scenarios, setScenarios] = useState<Scenario[]>([]);
  const [tasks, setTasks] = useState<TaskCard[]>([]);
  const [cases, setCases] = useState<CaseEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [activeScenario, setActiveScenario] = useState<string | null>(null);
  const [keyword, setKeyword] = useState('');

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

  const visibleTasks = useMemo(() => {
    const kw = keyword.trim().toLowerCase();
    return tasks.filter((t) => {
      if (activeScenario && t.scenario.slug !== activeScenario) return false;
      if (!kw) return true;
      return (
        t.title.toLowerCase().includes(kw) ||
        t.summary.toLowerCase().includes(kw) ||
        t.tags.some((tag) => tag.toLowerCase().includes(kw))
      );
    });
  }, [tasks, activeScenario, keyword]);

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
        <Typography.Title level={4}>实验列表</Typography.Title>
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
    </Space>
  );
}
