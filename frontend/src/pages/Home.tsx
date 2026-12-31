import { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { App, Button, Checkbox, Input, Modal, Segmented, Select, Spin, Tag, Typography } from 'antd';
import {
  ApartmentOutlined,
  AppstoreOutlined,
  ClockCircleOutlined,
  DatabaseOutlined,
  NodeIndexOutlined,
  SafetyOutlined,
  SaveOutlined,
  SearchOutlined,
  SwapOutlined,
  TableOutlined,
  ThunderboltOutlined,
  WarningOutlined,
} from '@ant-design/icons';
import { api, difficultyText, engineText, putJson, type CaseEntry, type Scenario, type TaskCard, type UserDto } from '../api';
import { useAuth } from '../App';
import OnboardingModal from '../components/OnboardingModal';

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

const SCENARIO_ICONS: Record<string, React.ReactNode> = {
  design: <TableOutlined />,
  seed: <DatabaseOutlined />,
  backup: <SaveOutlined />,
  migrate: <SwapOutlined />,
  perf: <ThunderboltOutlined />,
  security: <SafetyOutlined />,
  replication: <NodeIndexOutlined />,
};

function difficultyDots(d: number) {
  return (
    <span className="diff-dots" title={`难度 ${d} · ${difficultyText(d)}`}>
      {[1, 2, 3, 4, 5].map((n) => (
        <i key={n} className={n <= d ? 'on' : ''} />
      ))}
    </span>
  );
}

const TOPOLOGY_LABEL: Record<string, string> = {
  single: '单节点',
  migration: '迁移',
  'mysql-replication': 'MySQL 主从',
  'pg-replication': 'PostgreSQL 主从',
};

export default function HomePage() {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const { user, setUser, features } = useAuth();
  const [scenarios, setScenarios] = useState<Scenario[]>([]);
  const [tasks, setTasks] = useState<TaskCard[]>([]);
  const [cases, setCases] = useState<CaseEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [activeScenario, setActiveScenario] = useState<string | null>(null);
  const [view, setView] = useState<'tasks' | 'cases'>('tasks');
  const [keyword, setKeyword] = useState('');
  const [engineFilter, setEngineFilter] = useState<string>('all');
  const [difficultyFilter, setDifficultyFilter] = useState<number | 'all'>('all');
  const [interestsOpen, setInterestsOpen] = useState(false);
  const [onboardingOpen, setOnboardingOpen] = useState(false);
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

  // 首次登录新手引导（平台全局开关控制；用户可勾选不再显示）
  useEffect(() => {
    if (!user || !features.onboardingEnabled) return;
    if (localStorage.getItem('dtp_onboarding_v1_done') === '1') return;
    setOnboardingOpen(true);
  }, [user, features.onboardingEnabled]);

  // 首次登录引导（F-01-04）：无兴趣偏好且本次会话未跳过时弹出，仅影响场景排序
  useEffect(() => {
    if (!user || loading || onboardingOpen) return;
    if (user.interests.length > 0) return;
    if (sessionStorage.getItem('dtp-interest-prompt-dismissed') === '1') return;
    setInterestDraft([]);
    setInterestsOpen(true);
  }, [user, loading, onboardingOpen]);

  const closeOnboarding = (dontShowAgain: boolean) => {
    if (dontShowAgain) localStorage.setItem('dtp_onboarding_v1_done', '1');
    setOnboardingOpen(false);
  };

  const kw = keyword.trim().toLowerCase();

  const visibleTasks = useMemo(() => {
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

  const visibleCases = useMemo(() => {
    return cases.filter((c) => {
      if (activeScenario && c.scenario.slug !== activeScenario) return false;
      if (difficultyFilter !== 'all' && c.difficulty !== difficultyFilter) return false;
      if (!kw) return true;
      return c.title.toLowerCase().includes(kw) || c.symptom.toLowerCase().includes(kw);
    });
  }, [cases, activeScenario, keyword, difficultyFilter]);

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

  const completedCount = tasks.filter((t) => t.my.state === 'completed').length;
  const inProgressCount = tasks.filter((t) => t.my.state === 'in_progress').length;
  const hasFilters = engineFilter !== 'all' || difficultyFilter !== 'all' || keyword.trim().length > 0;

  return (
    <div>
      <div className="home-hero">
        <div>
          <h1 className="page-title">你好，{user?.displayName ?? '同学'}</h1>
          <p className="page-sub">选择一个场景开始练习，每个实验都在独立沙箱中进行，完成度实时更新。</p>
          <span style={{ display: 'inline-flex', gap: 16, alignItems: 'center' }}>
            <Typography.Link
              style={{ fontSize: 12 }}
              onClick={() => {
                setInterestDraft(user?.interests ?? []);
                setInterestsOpen(true);
              }}
            >
              调整兴趣偏好（影响场景排序）
            </Typography.Link>
            {features.onboardingEnabled && (
              <Typography.Link style={{ fontSize: 12 }} onClick={() => setOnboardingOpen(true)}>
                重看新手引导
              </Typography.Link>
            )}
          </span>
        </div>
        <div className="hero-stats">
          <div className="hero-stat">
            <div className="v">{tasks.length}</div>
            <div className="l">全部实验</div>
          </div>
          <div className="hero-stat">
            <div className="v">{completedCount}</div>
            <div className="l">已完成</div>
          </div>
          <div className="hero-stat">
            <div className="v" style={{ color: inProgressCount > 0 ? 'var(--warning)' : undefined }}>
              {inProgressCount}
            </div>
            <div className="l">进行中</div>
          </div>
        </div>
      </div>

      <div className="scenario-grid">
        <button
          className={`scenario-tile${activeScenario === null ? ' active' : ''}`}
          onClick={() => setActiveScenario(null)}
        >
          <span className="name">
            <AppstoreOutlined /> 全部场景
          </span>
          <span className="desc">查看所有已发布的实操实验与故障案例入口</span>
          <span className="foot">
            <span>{tasks.length} 个实验</span>
          </span>
        </button>
        {scenarios.map((s) => (
          <button
            key={s.slug}
            className={`scenario-tile${activeScenario === s.slug ? ' active' : ''}`}
            onClick={() => setActiveScenario(activeScenario === s.slug ? null : s.slug)}
          >
            <span className="name">
              {SCENARIO_ICONS[s.slug] ?? <ApartmentOutlined />} {s.name}
            </span>
            <span className="desc">{s.description}</span>
            <span className="foot">
              <span>{s.labCount} 个实验</span>
              {s.myCompletedCount > 0 && <span className="done">已完成 {s.myCompletedCount}</span>}
            </span>
          </button>
        ))}
      </div>

      <div className="toolbar">
        <Segmented
          value={view}
          onChange={(v) => setView(v as 'tasks' | 'cases')}
          options={[
            { label: `实验 ${visibleTasks.length}`, value: 'tasks' },
            { label: `故障案例 ${visibleCases.length}`, value: 'cases' },
          ]}
        />
        <Input
          allowClear
          prefix={<SearchOutlined style={{ color: 'var(--text-3)' }} />}
          placeholder="搜索实验标题、简介或标签"
          style={{ width: 260 }}
          value={keyword}
          onChange={(e) => setKeyword(e.target.value)}
        />
        <div className="grow" />
        {view === 'tasks' && (
          <Select
            style={{ width: 140 }}
            value={engineFilter}
            onChange={setEngineFilter}
            options={ENGINE_OPTIONS}
          />
        )}
        <Select
          style={{ width: 150 }}
          value={difficultyFilter}
          onChange={setDifficultyFilter}
          options={DIFFICULTY_OPTIONS}
        />
        {hasFilters && (
          <Button
            onClick={() => {
              setEngineFilter('all');
              setDifficultyFilter('all');
              setKeyword('');
            }}
          >
            清除筛选
          </Button>
        )}
      </div>

      {view === 'tasks' ? (
        visibleTasks.length === 0 ? (
          <div className="surface empty-hint">没有匹配的实验，调整筛选条件或搜索关键词试试。</div>
        ) : (
          <div className="task-grid">
            {visibleTasks.map((t) => (
              <button key={t.slug} className="task-card" onClick={() => navigate(`/tasks/${t.slug}`)}>
                <div className="task-card-top">
                  <span className="scenario">{t.scenario.name}</span>
                  {t.my.state === 'completed' ? (
                    <span className="pill success">已完成 100%</span>
                  ) : t.my.state === 'in_progress' ? (
                    <span className="pill primary">进行中 {t.my.completion}%</span>
                  ) : (
                    difficultyDots(t.difficulty)
                  )}
                </div>
                <h4>{t.title}</h4>
                <p>{t.summary}</p>
                <div className="task-meta">
                  {t.dbEngine === 'postgresql' && <span className="pill primary">主推</span>}
                  <span className="meta-item mono">{engineText(t.dbEngine)}</span>
                  <span className="meta-item">
                    <ClockCircleOutlined /> {t.estimatedMinutes} 分钟
                  </span>
                  <span className="meta-item">{TOPOLOGY_LABEL[t.topology] ?? t.topology}</span>
                  {t.my.state !== 'not_started' && (
                    <span className="meta-item muted">{difficultyText(t.difficulty)}</span>
                  )}
                </div>
              </button>
            ))}
          </div>
        )
      ) : visibleCases.length === 0 ? (
        <div className="surface empty-hint">没有匹配的故障案例。</div>
      ) : (
        <div className="case-grid">
          {visibleCases.map((c) => (
            <button key={c.slug} className="case-card" onClick={() => navigate(`/tasks/${c.taskSlug}`)}>
              <div className="case-top">
                <span className="case-title">
                  <WarningOutlined style={{ color: 'var(--warning)', marginRight: 6 }} />
                  {c.title}
                </span>
                <Tag color="volcano" style={{ marginInlineEnd: 0 }}>
                  {difficultyText(c.difficulty)}
                </Tag>
              </div>
              <div className="case-symptom">{c.symptom}</div>
              <span className="pill">{c.scenario.name}</span>
            </button>
          ))}
        </div>
      )}

      <OnboardingModal open={onboardingOpen} onClose={closeOnboarding} />

      <Modal
        open={interestsOpen}
        title="选择你感兴趣的领域"
        onCancel={skipInterests}
        maskClosable={false}
        footer={
          <>
            <Button onClick={skipInterests} disabled={savingInterests}>
              跳过
            </Button>
            <Button type="primary" loading={savingInterests} onClick={() => void saveInterests(interestDraft)}>
              保存偏好
            </Button>
          </>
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
    </div>
  );
}
