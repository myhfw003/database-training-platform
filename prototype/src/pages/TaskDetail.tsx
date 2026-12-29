import { useEffect, useState } from 'react';
import { Button, Modal, Space, Steps, Tag, Typography } from 'antd';
import { ArrowLeftOutlined, PlayCircleFilled } from '@ant-design/icons';
import { useNavigate, useParams } from 'react-router-dom';
import {
  checkpointsOfT2,
  findTask,
  MODULES,
  scenarioStepsT2,
} from '../mocks/data';
import ModuleGlyph from '../components/diagrams/ModuleGlyph';
import ScenarioFlow from '../components/diagrams/ScenarioFlow';
import TopologyDiagram from '../components/diagrams/TopologyDiagram';

type Phase = 'queue' | 'provisioning' | 'done';

export default function TaskDetail() {
  const { taskId } = useParams();
  const navigate = useNavigate();
  const task = taskId ? findTask(taskId) : undefined;
  const [open, setOpen] = useState(false);
  const [phase, setPhase] = useState<Phase>('queue');

  useEffect(() => {
    if (!open) return;
    const t1 = window.setTimeout(() => setPhase('provisioning'), 1500);
    const t2 = window.setTimeout(() => {
      setPhase('done');
      navigate('/attempts/128');
    }, 3200);
    return () => {
      window.clearTimeout(t1);
      window.clearTimeout(t2);
    };
  }, [open, navigate]);

  if (!task) {
    return <div className="muted">未找到任务</div>;
  }

  const mod = MODULES[task.module];
  const summary = task.summary.replace('${invoices}', 'invoices');

  return (
    <div className="fade-up">
      <Button
        type="text"
        icon={<ArrowLeftOutlined />}
        onClick={() => navigate('/courses')}
        style={{ marginBottom: 12, color: 'var(--muted)', paddingLeft: 0 }}
      >
        返回任务列表
      </Button>

      <div className="panel" style={{ padding: '20px 22px', marginBottom: 16 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <div
            style={{
              width: 44,
              height: 44,
              borderRadius: 11,
              display: 'grid',
              placeItems: 'center',
              background: `${mod.color}1f`,
              border: `1px solid ${mod.color}55`,
              color: mod.color,
            }}
          >
            <ModuleGlyph kind={task.module} size={24} />
          </div>
          <div>
            <Typography.Title level={3} style={{ margin: 0, fontSize: 21 }}>
              {task.title}
            </Typography.Title>
            <div style={{ marginTop: 6, display: 'flex', gap: 8, alignItems: 'center' }}>
              <span style={{ fontSize: 12, color: mod.color }}>{mod.label}</span>
              <span className="dim">·</span>
              <span className="dim" style={{ fontSize: 12 }}>
                难度 {task.difficulty}/5
              </span>
              <span className="dim">·</span>
              <span className="dim" style={{ fontSize: 12 }}>
                建议 {task.minutes} 分钟
              </span>
            </div>
          </div>
        </div>
        <Typography.Paragraph style={{ margin: '16px 0 0', color: '#c3d2e8', lineHeight: 1.85, fontSize: 14 }}>
          {summary}
        </Typography.Paragraph>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) 330px', gap: 16, alignItems: 'start' }}>
        <div style={{ display: 'grid', gap: 16 }}>
          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">这个任务会发生什么</div>
              <span className="dim" style={{ fontSize: 12 }}>
                开始任务后按 1 → 4 顺序发生
              </span>
            </div>
            <div className="panel-body">
              <ScenarioFlow
                steps={scenarioStepsT2}
                states={['pending', 'pending', 'active', 'pending']}
              />
              <div
                style={{
                  marginTop: 18,
                  padding: '10px 12px',
                  borderRadius: 8,
                  background: 'rgba(251,191,36,0.07)',
                  border: '1px solid rgba(251,191,36,0.3)',
                  fontSize: 12.5,
                  color: '#fcd34d',
                  lineHeight: 1.7,
                }}
              >
                故障注入在环境准备阶段完成，你看不到注入脚本；排查与恢复由你通过 SQL 工作台或终端完成。
              </div>
            </div>
          </div>

          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">评分检查点</div>
              <span className="dim" style={{ fontSize: 12 }}>
                提交后统一校验
              </span>
            </div>
            <div className="panel-body" style={{ display: 'grid', gap: 10 }}>
              {checkpointsOfT2.map((cp) => (
                <div
                  key={cp.id}
                  style={{
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'space-between',
                    gap: 12,
                    border: '1px solid var(--line-soft)',
                    borderRadius: 10,
                    padding: '10px 12px',
                    background: 'rgba(9,16,31,0.5)',
                  }}
                >
                  <div style={{ fontSize: 13.5 }}>{cp.title}</div>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexShrink: 0 }}>
                    <div style={{ width: 80, height: 6, background: '#16253f', borderRadius: 3, overflow: 'hidden' }}>
                      <div style={{ width: `${cp.weight * 100}%`, height: '100%', background: '#4c8dff' }} />
                    </div>
                    <span className="mono" style={{ fontSize: 12, color: '#9fc2ff', width: 46, textAlign: 'right' }}>
                      {Math.round(cp.weight * 100)}%
                    </span>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>

        <div style={{ display: 'grid', gap: 16, position: 'sticky', top: 20 }}>
          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">环境</div>
              <Tag style={{ marginInlineEnd: 0, background: 'rgba(52,211,153,0.1)', borderColor: 'rgba(52,211,153,0.35)', color: '#6ee7b7' }}>
                MySQL 8.4
              </Tag>
            </div>
            <div className="panel-body" style={{ paddingTop: 12 }}>
              <TopologyDiagram kind="single" compact fault={false} />
            </div>
          </div>

          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">历史尝试</div>
            </div>
            <div className="panel-body" style={{ paddingTop: 12 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <span style={{ width: 8, height: 8, borderRadius: '50%', background: '#fbbf24' }} />
                <div style={{ flex: 1 }}>
                  <div style={{ fontSize: 13 }}>12-28 10:20</div>
                  <div className="dim" style={{ fontSize: 11.5, marginTop: 2 }}>
                    未通过 · 40 分
                  </div>
                </div>
                <Button size="small" type="link" disabled>
                  查看
                </Button>
              </div>
              <div className="dim" style={{ fontSize: 12, marginTop: 12, lineHeight: 1.7 }}>
                重来会创建新的尝试与新的沙箱，历史记录保留。
              </div>
            </div>
          </div>

          <Button
            type="primary"
            size="large"
            icon={<PlayCircleFilled />}
            block
            onClick={() => {
              setPhase('queue');
              setOpen(true);
            }}
          >
            开始任务
          </Button>
        </div>
      </div>

      <Modal open={open} title="准备任务环境" footer={null} closable={false} maskClosable={false} keyboard={false} width={480}>
        <div style={{ paddingTop: 8 }}>
          <Steps
            direction="vertical"
            size="small"
            current={phase === 'queue' ? 0 : phase === 'provisioning' ? 1 : 2}
            items={[
              { title: '排队中', description: phase === 'queue' ? '当前第 2 位，预计等待 10 秒' : '已完成排队' },
              {
                title: '环境准备中',
                description: phase === 'provisioning' ? '创建沙箱容器、执行初始化与故障注入…' : '等待中',
              },
              { title: '环境就绪', description: '自动进入沙箱工作区' },
            ]}
          />
          <Space style={{ marginTop: 8 }}>
            <span className="feature-chip">独立容器</span>
            <span className="feature-chip">按尝试隔离</span>
            <span className="feature-chip">约 15 秒</span>
          </Space>
        </div>
      </Modal>
    </div>
  );
}
