import { Space, Tag, Typography } from 'antd';
import { LockOutlined, RightOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { chapters, MODULES, type Chapter, type TaskCard } from '../mocks/data';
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

function statusMeta(t: TaskCard) {
  switch (t.status) {
    case 'done':
      return { text: `已完成 · ${t.score} 分`, color: '#34d399', bg: 'rgba(52,211,153,0.12)' };
    case 'in_progress':
      return { text: '进行中', color: '#8fb8ff', bg: 'rgba(76,141,255,0.14)' };
    case 'failed':
      return { text: '未通过 · 可重来', color: '#fcd34d', bg: 'rgba(251,191,36,0.12)' };
    default:
      return { text: '未开始', color: '#8da2c0', bg: 'rgba(141,162,192,0.08)' };
  }
}

function chapterState(ch: Chapter): 'done' | 'active' | 'locked' {
  if (ch.locked) return 'locked';
  return ch.tasks.every((t) => t.status === 'done') ? 'done' : 'active';
}

function LockedPanel({ chapter }: { chapter: Chapter }) {
  return (
    <div
      className="panel grid-bg"
      style={{ padding: '22px 24px', display: 'flex', gap: 22, alignItems: 'center' }}
    >
      <svg width="76" height="76" viewBox="0 0 76 76" fill="none" aria-hidden style={{ flexShrink: 0 }}>
        <rect x="8" y="8" width="60" height="60" rx="16" fill="rgba(16,28,51,0.85)" stroke="#22375b" />
        <rect x="25" y="34" width="26" height="20" rx="5" fill="none" stroke="#64799a" strokeWidth="2" />
        <path d="M30 34v-5a8 8 0 0 1 16 0v5" fill="none" stroke="#64799a" strokeWidth="2" strokeLinecap="round" />
        <circle cx="38" cy="44" r="2.4" fill="#64799a" />
      </svg>
      <div>
        <div style={{ fontSize: 14, fontWeight: 600, color: '#9fb8dd' }}>
          <LockOutlined style={{ marginRight: 6 }} />
          完成前置章节后解锁
        </div>
        <div className="muted" style={{ fontSize: 12.5, marginTop: 6, lineHeight: 1.8 }}>
          {chapter.lockedReason}
        </div>
        <Space size={6} style={{ marginTop: 10, flexWrap: 'wrap' }}>
          {chapter.tasks.map((t) => (
            <Tag key={t.id} style={{ background: 'transparent', borderColor: '#22375b', color: '#7c90b0' }}>
              {t.title}
            </Tag>
          ))}
        </Space>
      </div>
    </div>
  );
}

export default function Courses() {
  const navigate = useNavigate();
  const total = chapters.reduce((s, c) => s + c.tasks.length, 0);
  const done = chapters.reduce((s, c) => s + c.tasks.filter((t) => t.status === 'done').length, 0);

  return (
    <div className="fade-up">
      <PageTitle
        title="我的课程：数据库应用基础"
        sub={`共 ${total} 个任务，已完成 ${done} 个。按章节顺序推进，完成前置章节解锁后续场景。`}
      />

      {/* 学习路径 */}
      <div className="panel" style={{ padding: '18px 22px', marginBottom: 22 }}>
        <div style={{ display: 'flex', alignItems: 'flex-start' }}>
          {chapters.map((ch, i) => {
            const st = chapterState(ch);
            const cn = ['一', '二', '三', '四', '五'][i] ?? i + 1;
            return (
              <div key={ch.id} style={{ display: 'flex', flex: i === chapters.length - 1 ? '0 0 auto' : 1, alignItems: 'flex-start' }}>
                <div className="path-step">
                  <div className={`path-dot ${st === 'done' ? 'done' : st === 'active' ? 'active' : ''}`}>
                    {st === 'done' ? (
                      <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round">
                        <path d="M5 12.5l4.5 4.5L19 7.5" />
                      </svg>
                    ) : st === 'locked' ? (
                      <LockOutlined style={{ fontSize: 12 }} />
                    ) : (
                      cn
                    )}
                  </div>
                  <div style={{ minWidth: 0 }}>
                    <div style={{ fontSize: 13.5, fontWeight: 600, color: st === 'locked' ? '#7c90b0' : '#e6edf7' }}>
                      {ch.title.replace(/^第.章\s*/, '')}
                    </div>
                    <div className="dim" style={{ fontSize: 11.5, marginTop: 4 }}>
                      {st === 'locked'
                        ? '未解锁'
                        : `${ch.tasks.filter((t) => t.status === 'done').length}/${ch.tasks.length} 完成`}
                    </div>
                  </div>
                </div>
                {i < chapters.length - 1 && <div className="path-line" />}
              </div>
            );
          })}
        </div>
      </div>

      {chapters.map((ch) => (
        <section key={ch.id} style={{ marginBottom: 26 }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 12 }}>
            <Typography.Title level={5} style={{ margin: 0, fontSize: 15 }}>
              {ch.title}
            </Typography.Title>
            {ch.locked ? (
              <span className="state-pill" style={{ color: '#8da2c0', background: 'rgba(141,162,192,0.08)', borderColor: '#22375b' }}>
                已锁定
              </span>
            ) : (
              <span className="state-pill live">
                <i />
                已解锁
              </span>
            )}
          </div>

          {ch.locked ? (
            <LockedPanel chapter={ch} />
          ) : (
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(300px, 1fr))', gap: 16 }}>
              {ch.tasks.map((t) => {
                const mod = MODULES[t.module];
                const sm = statusMeta(t);
                return (
                  <div
                    key={t.id}
                    className="task-card"
                    style={{ ['--accent' as string]: mod.color }}
                    onClick={() => navigate(`/tasks/${t.id}`)}
                    role="button"
                    tabIndex={0}
                    onKeyDown={(e) => e.key === 'Enter' && navigate(`/tasks/${t.id}`)}
                  >
                    <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                      <div
                        style={{
                          width: 36,
                          height: 36,
                          borderRadius: 9,
                          display: 'grid',
                          placeItems: 'center',
                          background: `${mod.color}1f`,
                          border: `1px solid ${mod.color}55`,
                          color: mod.color,
                          flexShrink: 0,
                        }}
                      >
                        <ModuleGlyph kind={t.module} size={20} />
                      </div>
                      <div style={{ minWidth: 0 }}>
                        <div style={{ fontSize: 14.5, fontWeight: 600, lineHeight: 1.3 }}>{t.title}</div>
                        <div style={{ fontSize: 11.5, color: mod.color, marginTop: 3 }}>{mod.label}</div>
                      </div>
                    </div>

                    <div className="muted" style={{ fontSize: 12.5, lineHeight: 1.7, margin: '12px 0', minHeight: 44 }}>
                      {t.summary.replace('${invoices}', 'invoices')}
                    </div>

                    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
                      <Space size={12}>
                        <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                          <DifficultyDots value={t.difficulty} />
                          <span className="dim" style={{ fontSize: 11.5 }}>
                            {t.minutes} 分钟
                          </span>
                        </span>
                      </Space>
                      <span
                        style={{
                          fontSize: 12,
                          padding: '2px 9px',
                          borderRadius: 999,
                          color: sm.color,
                          background: sm.bg,
                        }}
                      >
                        {sm.text}
                      </span>
                    </div>
                    <RightOutlined style={{ position: 'absolute', right: 14, top: 18, color: '#33496e', fontSize: 12 }} />
                  </div>
                );
              })}
            </div>
          )}
        </section>
      ))}
    </div>
  );
}
