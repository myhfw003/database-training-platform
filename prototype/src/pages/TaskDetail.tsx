import { useEffect, useState } from 'react';
import {
  Alert,
  Button,
  Card,
  Descriptions,
  Modal,
  Space,
  Steps,
  Tag,
  Typography,
} from 'antd';
import { ArrowLeftOutlined } from '@ant-design/icons';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import { findTask } from '../mocks/data';

type Phase = 'queue' | 'provisioning' | 'done';

export default function TaskDetail() {
  const { taskId } = useParams();
  const navigate = useNavigate();
  const location = useLocation();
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
    return <Alert type="warning" message="未找到任务" />;
  }

  const summary = task.summary.replace('${invoices}', 'invoices');

  return (
    <div>
      <Button
        type="text"
        icon={<ArrowLeftOutlined />}
        onClick={() => navigate('/courses')}
        style={{ marginBottom: 8 }}
      >
        返回任务列表
      </Button>

      <Card>
        <Space align="center" style={{ justifyContent: 'space-between', width: '100%' }}>
          <Typography.Title level={4} style={{ margin: 0 }}>
            {task.title}
          </Typography.Title>
          <Space>
            <Tag>难度 {'★'.repeat(task.difficulty)}</Tag>
            <Tag>{task.minutes} 分钟</Tag>
          </Space>
        </Space>

        <Typography.Paragraph style={{ marginTop: 16 }}>{summary}</Typography.Paragraph>

        <Descriptions bordered size="small" column={1} style={{ marginTop: 12 }}>
          <Descriptions.Item label="环境">{task.env}</Descriptions.Item>
          <Descriptions.Item label="考察点">{task.knowledgePoints.join('、')}</Descriptions.Item>
        </Descriptions>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Space direction="vertical" style={{ width: '100%' }}>
          <Alert
            type="info"
            showIcon
            message="历史尝试"
            description="12-28 10:20  未通过 40 分（可重来生成新的尝试）"
          />
          <div>
            <Button
              type="primary"
              size="large"
              onClick={() => {
                setPhase('queue');
                setOpen(true);
              }}
            >
              开始任务
            </Button>
          </div>
        </Space>
      </Card>

      <Modal
        open={open}
        title="准备任务环境"
        footer={null}
        closable={false}
        maskClosable={false}
        keyboard={false}
        width={460}
      >
        <Steps
          direction="vertical"
          size="small"
          current={phase === 'queue' ? 0 : phase === 'provisioning' ? 1 : 2}
          items={[
            { title: '排队中', description: phase === 'queue' ? '当前第 2 位，预计等待 10 秒' : '已完成排队' },
            {
              title: '环境准备中',
              description: phase === 'provisioning' ? '正在创建沙箱容器、执行初始化与故障注入…' : '等待中',
            },
            { title: '环境就绪', description: '自动进入沙箱工作区' },
          ]}
        />
        <Typography.Text type="secondary" style={{ display: 'block', marginTop: 8 }}>
          {location.pathname.includes('t2') ? '' : ''}
        </Typography.Text>
      </Modal>
    </div>
  );
}
