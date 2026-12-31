import { useState } from 'react';
import { Button, Checkbox, Modal, Space } from 'antd';
import {
  AppstoreOutlined,
  ExperimentOutlined,
  HistoryOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';

const STEPS = [
  {
    icon: <AppstoreOutlined />,
    title: '选一个场景开始',
    lines: [
      '首页按「设计 / 数据生成 / 备份 / 迁移 / 性能 / 安全 / 复制」七个场景组织实验。',
      '点击场景磁贴可以先筛选；实验卡片上会标明难度、数据库引擎和预计用时。',
      '第一次不知道选哪个，可以从难度 1–2 的实验开始。',
    ],
  },
  {
    icon: <ExperimentOutlined />,
    title: '进入沙箱动手做',
    lines: [
      '在实验详情页点「开始实验」，平台会创建一套独立的 MySQL / PostgreSQL 沙箱，通常几十秒内就绪。',
      '工作区里可以直接用 SQL 工作台和终端操作，左侧「实验说明」有检查点和权重。',
      '每个检查点会实时判定，顶部完成度环会随操作更新，不需要手动提交。',
    ],
  },
  {
    icon: <ThunderboltOutlined />,
    title: '卡住时看分步引导和提示',
    lines: [
      '「分步引导」里每个检查点都写了 目标 / 怎么做 / 要点。',
      '提示分三级：方向提示免费，方法提示和参考答案会使该检查点完成度折减，按需取用。',
      '也可以先用实验说明里的检查点列表自查，再决定要不要看提示。',
    ],
  },
  {
    icon: <HistoryOutlined />,
    title: '结束后复盘',
    lines: [
      '实验结束或达到 100% 后，在「我的记录」里可以查看每一步的达成情况与用时。',
      '复盘区提供知识点小结、参考答案要点和常见踩坑。',
      '需要再练一遍时，在记录里点「重来」即可重新开一个沙箱。',
    ],
  },
];

export default function OnboardingModal({
  open,
  onClose,
}: {
  open: boolean;
  onClose: (dontShowAgain: boolean) => void;
}) {
  const [step, setStep] = useState(0);
  const [dontShow, setDontShow] = useState(true);
  const current = STEPS[step];
  const isLast = step === STEPS.length - 1;

  return (
    <Modal
      open={open}
      title="欢迎使用数据库训练平台"
      onCancel={() => onClose(dontShow)}
      width={560}
      footer={
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <Checkbox checked={dontShow} onChange={(e) => setDontShow(e.target.checked)}>
            不再显示新手引导
          </Checkbox>
          <Space>
            {step > 0 && <Button onClick={() => setStep(step - 1)}>上一步</Button>}
            {isLast ? (
              <Button type="primary" onClick={() => onClose(dontShow)}>
                开始体验
              </Button>
            ) : (
              <Button type="primary" onClick={() => setStep(step + 1)}>
                下一步（{step + 1}/{STEPS.length}）
              </Button>
            )}
          </Space>
        </div>
      }
    >
      <div style={{ display: 'flex', gap: 6, marginBottom: 18 }}>
        {STEPS.map((s, i) => (
          <button
            key={i}
            aria-label={`第 ${i + 1} 步`}
            onClick={() => setStep(i)}
            style={{
              flex: 1,
              height: 4,
              borderRadius: 999,
              border: 0,
              cursor: 'pointer',
              background: i <= step ? 'var(--primary)' : 'var(--line)',
            }}
          />
        ))}
      </div>
      <div style={{ display: 'flex', gap: 14, alignItems: 'flex-start' }}>
        <span
          style={{
            width: 40,
            height: 40,
            borderRadius: 11,
            flex: 'none',
            display: 'grid',
            placeItems: 'center',
            fontSize: 18,
            color: 'var(--primary)',
            background: 'var(--primary-soft)',
            border: '1px solid rgba(92,225,230,.3)',
          }}
        >
          {current.icon}
        </span>
        <div>
          <div style={{ fontSize: 16, fontWeight: 600, marginBottom: 10 }}>{current.title}</div>
          <ul style={{ margin: 0, paddingLeft: 18, color: 'var(--text-2)', fontSize: 13, lineHeight: 1.85 }}>
            {current.lines.map((line) => (
              <li key={line}>{line}</li>
            ))}
          </ul>
        </div>
      </div>
    </Modal>
  );
}
