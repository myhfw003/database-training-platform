import { useMemo, useState } from 'react';
import { Input, Space, Tag, Typography } from 'antd';
import { ArrowRightOutlined, SearchOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import {
  cases,
  labs,
  MODULES,
  myRecords,
  SCENARIO_ORDER,
  type ModuleKind,
} from '../mocks/data';
import ModuleGlyph from '../components/diagrams/ModuleGlyph';
import { PageTitle } from '../components/Layout';

function DifficultyDots({ value }: { value: number }) {
  return (
    <span style={{ display: 'inline-flex', gap: 3, alignItems: 'center' }}>
      {Array.from({ length: 5 }, (_, i) => (
        <i
          key={i}
          style={{
            width: 6,
            height: 6,
            borderRadius: '50%',
            display: 'inline-block',
            background: i < value ? '#4c8dff' : '#22375b',
          }}
        />
      ))}
    </span>
  );
}

function completionTag(c: number) {
  if (c >= 100) return { text: '已完成 100%', color: '#34d399', bg: 'rgba(52,211,153,0.12)' };
  if (c > 0) return { text: `进行中 ${c}%`, color: '#8fb8ff', bg: 'rgba(76,141,255,0.14)' };
  return { text: '未开始', color: '#8da2c0', bg: 'rgba(141,162,192,0.08)' };
}

export default function Home() {
  const navigate = useNavigate();
  const [filter, setFilter] = useState<ModuleKind | null>(null);
  const [keyword, setKeyword] = useState('');

  const filteredLabs = useMemo(() => {
    const k = keyword.trim().toLowerCase();
    return labs.filter(
      (l) =>
        (!filter || l.scenario === filter) &&
        (!k ||
          l.title.toLowerCase().includes(k) ||
          l.summary.toLowerCase().includes(k) ||
          l.knowledgePoints.some((p) => p.toLowerCase().includes(k)))
    );
  }, [filter, keyword]);

  return (
    <div className="fade-up">
      <PageTitle
        title="今天想练点什么？"
        sub="七个典型数据库场景，每个场景都是独立的实操沙箱——不用按顺序，随时进入，完成度随操作实时更新。"
        right={
          <Input
            allowClear
            prefix={<SearchOutlined style={{ color: 'var(--dim)' }} />}
            placeholder="搜索实验、知识点…"
            style={{ width: 260 }}
            value={keyword}
            onChange={(e) => setKeyword(e.target.value)}
          />
        }
      />

      {/* 七个典型场景 */}
      <div
        style={{
          display: 'grid',
          gridTemplateColumns: 'repeat(auto-fill, minmax(240px, 1fr))',
          gap: 14,
          marginBottom: 26,
        }}
      >
        {SCENARIO_ORDER.map((slug) => {
          const m = MODULES[slug];
          const list = labs.filter((l) => l.scenario === slug);
          const done = list.filter((l) => l.myCompletion >= 100).length;
          const active = list.some((l) => l.myCompletion > 0 && l.myCompletion < 100);
          const activeCls = filter === slug;
          return (
            <button
              key={slug}
              type="button"
              onClick={() => setFilter(activeCls ? null : slug)}
              className="task-card"
              style={{
                ['--accent' as string]: m.color,
                textAlign: 'left',
                color: 'inherit',
                fontFamily: 'inherit',
                borderColor: activeCls ? m.color : undefined,
                boxShadow: activeCls ? `0 0 0 3px ${m.color}22` : undefined,
              }}
            >
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <div
                  style={{
                    width: 38,
                    height: 38,
                    borderRadius: 10,
                    display: 'grid',
                    placeItems: 'center',
                    background: `${m.color}1f`,
                    border: `1px solid ${m.color}55`,
                    color: m.color,
                    flexShrink: 0,
                  }}
                >
                  <ModuleGlyph kind={slug} size={22} />
                </div>
                <div>
                  <div style={{ fontSize: 15, fontWeight: 600 }}>{m.label}</div>
                  <div className="dim" style={{ fontSize: 11.5, marginTop: 2 }}>
                    {list.length} 个实验{done > 0 ? ` · 已完成 ${done}` : ''}
                    {active ? ' · 进行中' : ''}
                  </div>
                </div>
              </div>
              <div className="muted" style={{ fontSize: 12.5, lineHeight: 1.7, margin: '12px 0 14px', minHeight: 42 }}>
                {m.desc}
              </div>
              <div style={{ height: 5, background: '#16253f', borderRadius: 3, overflow: 'hidden' }}>
                <div
                  style={{
                    width: `${list.length ? (done / list.length) * 100 : 0}%`,
                    height: '100%',
                    background: `linear-gradient(90deg, ${m.color}, #4c8dff)`,
                    transition: 'width 0.5s ease',
                  }}
                />
              </div>
            </button>
          );
        })}
      </div>

      {/* 故障案例入口 */}
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 10, marginBottom: 12 }}>
        <Typography.Title level={5} style={{ margin: 0, fontSize: 15 }}>
          故障案例
        </Typography.Title>
        <span className="dim" style={{ fontSize: 12 }}>
          从故障现象出发，直达对应的实操实验
        </span>
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(280px, 1fr))', gap: 12, marginBottom: 28 }}>
        {cases.map((c) => {
          const m = MODULES[c.scenario];
          return (
            <div
              key={c.slug}
              onClick={() => navigate(`/labs/${c.labId}`)}
              role="button"
              tabIndex={0}
              onKeyDown={(e) => e.key === 'Enter' && navigate(`/labs/${c.labId}`)}
              style={{
                border: '1px solid var(--line)',
                borderRadius: 10,
                padding: '12px 14px',
                background: 'rgba(11,20,38,0.75)',
                cursor: 'pointer',
                display: 'flex',
                gap: 12,
                alignItems: 'flex-start',
                transition: 'border-color 0.18s ease, transform 0.18s ease',
              }}
              onMouseEnter={(e) => {
                e.currentTarget.style.borderColor = m.color;
                e.currentTarget.style.transform = 'translateY(-1px)';
              }}
              onMouseLeave={(e) => {
                e.currentTarget.style.borderColor = 'var(--line)';
                e.currentTarget.style.transform = 'none';
              }}
            >
              <span
                style={{
                  width: 30,
                  height: 30,
                  borderRadius: 8,
                  display: 'grid',
                  placeItems: 'center',
                  background: `${m.color}1f`,
                  border: `1px solid ${m.color}55`,
                  color: m.color,
                  flexShrink: 0,
                }}
              >
                <ModuleGlyph kind={c.scenario} size={17} />
              </span>
              <div style={{ flex: 1, minWidth: 0 }}>
                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}>
                  <span style={{ fontSize: 13.5, fontWeight: 600 }}>{c.title}</span>
                  <ArrowRightOutlined style={{ color: 'var(--dim)', fontSize: 11 }} />
                </div>
                <div className="muted" style={{ fontSize: 12, lineHeight: 1.65, marginTop: 4 }}>
                  {c.symptom}
                </div>
                <Tag
                  style={{
                    marginTop: 8,
                    marginInlineEnd: 0,
                    background: 'transparent',
                    borderColor: `${m.color}55`,
                    color: m.color,
                    fontSize: 11,
                  }}
                >
                  {m.label}
                </Tag>
              </div>
            </div>
          );
        })}
      </div>

      {/* 实验列表 */}
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 10, marginBottom: 12 }}>
        <Typography.Title level={5} style={{ margin: 0, fontSize: 15 }}>
          {filter ? `${MODULES[filter].label} · 实验` : '全部实验'}
        </Typography.Title>
        <span className="dim" style={{ fontSize: 12 }}>
          共 {filteredLabs.length} 个
        </span>
        {filter && (
          <button
            type="button"
            onClick={() => setFilter(null)}
            style={{
              background: 'none',
              border: 'none',
              color: '#8fb8ff',
              cursor: 'pointer',
              fontSize: 12,
              padding: 0,
            }}
          >
            清除筛选
          </button>
        )}
      </div>

      {filteredLabs.length === 0 ? (
        <div className="panel" style={{ padding: 28, textAlign: 'center' }}>
          <div className="muted" style={{ fontSize: 13 }}>
            没有匹配「{keyword}」的实验。
          </div>
        </div>
      ) : (
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(300px, 1fr))', gap: 16 }}>
          {filteredLabs.map((l) => {
            const m = MODULES[l.scenario];
            const cm = completionTag(l.myCompletion);
            return (
              <div
                key={l.id}
                className="task-card"
                style={{ ['--accent' as string]: m.color }}
                onClick={() => navigate(`/labs/${l.id}`)}
                role="button"
                tabIndex={0}
                onKeyDown={(e) => e.key === 'Enter' && navigate(`/labs/${l.id}`)}
              >
                <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                  <div
                    style={{
                      width: 36,
                      height: 36,
                      borderRadius: 9,
                      display: 'grid',
                      placeItems: 'center',
                      background: `${m.color}1f`,
                      border: `1px solid ${m.color}55`,
                      color: m.color,
                      flexShrink: 0,
                    }}
                  >
                    <ModuleGlyph kind={l.scenario} size={20} />
                  </div>
                  <div style={{ minWidth: 0 }}>
                    <div style={{ fontSize: 14.5, fontWeight: 600, lineHeight: 1.3 }}>{l.title}</div>
                    <div style={{ fontSize: 11.5, color: m.color, marginTop: 3 }}>
                      {m.label} · {l.db}
                    </div>
                  </div>
                </div>

                <div className="muted" style={{ fontSize: 12.5, lineHeight: 1.7, margin: '12px 0', minHeight: 44 }}>
                  {l.summary.replace('${invoices}', 'invoices')}
                </div>

                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
                  <Space size={12}>
                    <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                      <DifficultyDots value={l.difficulty} />
                      <span className="dim" style={{ fontSize: 11.5 }}>
                        {l.minutes} 分钟
                      </span>
                    </span>
                  </Space>
                  <span
                    style={{
                      fontSize: 12,
                      padding: '2px 9px',
                      borderRadius: 999,
                      color: cm.color,
                      background: cm.bg,
                    }}
                  >
                    {cm.text}
                  </span>
                </div>
                {l.myCompletion > 0 && l.myCompletion < 100 && (
                  <div style={{ height: 4, background: '#16253f', borderRadius: 2, overflow: 'hidden', marginTop: 10 }}>
                    <div
                      style={{
                        width: `${l.myCompletion}%`,
                        height: '100%',
                        background: 'linear-gradient(90deg, #4c8dff, #34d399)',
                      }}
                    />
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
}
