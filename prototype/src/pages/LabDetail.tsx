import { useEffect, useState } from 'react';
import { Button, Modal, Space, Steps, Tag, Typography } from 'antd';
import { ArrowLeftOutlined, PlayCircleFilled } from '@ant-design/icons';
import { useNavigate, useParams } from 'react-router-dom';
import {
  findLab,
  getCheckpoints,
  MODULES,
  myRecords,
  scenarioStepsFor,
} from '../mocks/data';
import ModuleGlyph from '../components/diagrams/ModuleGlyph';
import ScenarioFlow from '../components/diagrams/ScenarioFlow';
import TopologyDiagram from '../components/diagrams/TopologyDiagram';

type Phase = 'queue' | 'provisioning' | 'done';

export default function LabDetail() {
  const { slug } = useParams();
  const navigate = useNavigate();
  const lab = slug ? findLab(slug) : undefined;
  const [open, setOpen] = useState(false);
  const [phase, setPhase] = useState<Phase>('queue');

  useEffect(() => {
    if (!open) return;
    const t1 = window.setTimeout(() => setPhase('provisioning'), 1500);
    const t2 = window.setTimeout(() => {
      setPhase('done');
      if (lab) sessionStorage.setItem('dtp_current_lab', lab.id);
      navigate('/workspace/128');
    }, 3200);
    return () => {
      window.clearTimeout(t1);
      window.clearTimeout(t2);
    };
  }, [open, navigate, lab]);

  if (!lab) {
    return <div className="muted">未找到实验</div>;
  }

  const mod = MODULES[lab.scenario];
  const summary = lab.summary.replace('${invoices}', 'invoices');
  const steps = scenarioStepsFor(lab);
  const checkpoints = getCheckpoints(lab.id);
  const history = myRecords.filter((r) => r.labId === lab.id);
  const topoKind =
    lab.scenario === 'replication' ? 'replication' : lab.scenario === 'migrate' ? 'migration' : 'single';

  return (
    <div className="fade-up">
      <Button
        type="text"
        icon={<ArrowLeftOutlined />}
        onClick={() => navigate('/')}
        style={{ marginBottom: 12, color: 'var(--muted)', paddingLeft: 0 }}
      >
        返回场景广场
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
            <ModuleGlyph kind={lab.scenario} size={24} />
          </div>
          <div>
            <Typography.Title level={3} style={{ margin: 0, fontSize: 21 }}>
              {lab.title}
            </Typography.Title>
            <div style={{ marginTop: 6, display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
              <span style={{ fontSize: 12, color: mod.color }}>{mod.label}</span>
              <span className="dim">·</span>
              <span className="dim" style={{ fontSize: 12 }}>{lab.db}</span>
              <span className="dim">·</span>
              <span className="dim" style={{ fontSize: 12 }}>难度 {lab.difficulty}/5</span>
              <span className="dim">·</span>
              <span className="dim" style={{ fontSize: 12 }}>建议 {lab.minutes} 分钟</span>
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
              <div className="panel-title">这个实验会发生什么</div>
              <span className="dim" style={{ fontSize: 12 }}>
                按 1 → 4 依次发生，第 4 步贯穿整个操作过程
              </span>
            </div>
            <div className="panel-body">
              <ScenarioFlow steps={steps} states={['pending', 'pending', 'active', 'pending']} />
              <div
                style={{
                  marginTop: 18,
                  padding: '10px 12px',
                  borderRadius: 8,
                  background: 'rgba(76,141,255,0.08)',
                  border: '1px solid rgba(76,141,255,0.3)',
                  fontSize: 12.5,
                  color: '#b9d2ff',
                  lineHeight: 1.7,
                }}
              >
                没有“提交”步骤：你每执行一次 SQL 或命令，平台就在后台重新判定检查点，完成度随之变化；达到 100% 自动完成。
              </div>
            </div>
          </div>

          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">实时判定的检查点</div>
              <span className="dim" style={{ fontSize: 12 }}>
                完成度 = 已达成检查点权重之和（查看提示后该项按 50% 计）
              </span>
            </div>
            <div className="panel-body" style={{ display: 'grid', gap: 10 }}>
              {checkpoints.map((cp) => (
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
                      <div
                        style={{
                          width: `${(cp.weight / checkpoints.reduce((s, c) => s + c.weight, 0)) * 100}%`,
                          height: '100%',
                          background: '#4c8dff',
                        }}
                      />
                    </div>
                    <span className="mono" style={{ fontSize: 12, color: '#9fc2ff', width: 52, textAlign: 'right' }}>
                      {Math.round((cp.weight / checkpoints.reduce((s, c) => s + c.weight, 0)) * 100)}%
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
                {lab.db}
              </Tag>
            </div>
            <div className="panel-body" style={{ paddingTop: 12 }}>
              <TopologyDiagram kind={topoKind} compact fault={lab.scenario === 'backup'} />
            </div>
          </div>

          <div className="panel">
            <div className="panel-head">
              <div className="panel-title">我的记录</div>
            </div>
            <div className="panel-body" style={{ paddingTop: 12 }}>
              {history.length === 0 ? (
                <div className="dim" style={{ fontSize: 12, lineHeight: 1.7 }}>
                  还没有做过这个实验。每次尝试都会记录完成度，重来不会覆盖历史。
                </div>
              ) : (
                history.map((h) => (
                  <div key={h.id} style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 10 }}>
                    <span
                      style={{
                        width: 8,
                        height: 8,
                        borderRadius: '50%',
                        background: h.completion >= 100 ? '#34d399' : '#fbbf24',
                      }}
                    />
                    <div style={{ flex: 1 }}>
                      <div style={{ fontSize: 13 }}>{h.at}</div>
                      <div className="dim" style={{ fontSize: 11.5, marginTop: 2 }}>
                        {h.status} · 完成度 {h.completion}%
                      </div>
                    </div>
                  </div>
                ))
              )}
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
            {lab.myCompletion > 0 && lab.myCompletion < 100 ? '继续实验（重新开始）' : '开始实验'}
          </Button>
        </div>
      </div>

      <Modal open={open} title="准备实验环境" footer={null} closable={false} maskClosable={false} keyboard={false} width={480}>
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
              { title: '环境就绪', description: '自动进入工作区，完成度从 0% 开始' },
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
