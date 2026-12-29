import { useEffect, useMemo, useState } from 'react';
import {
  Alert,
  Button,
  Descriptions,
  Drawer,
  Modal,
  Space,
  Tag,
  Tabs,
  Typography,
  message,
} from 'antd';
import { ClockCircleOutlined, ApiOutlined } from '@ant-design/icons';
import { useNavigate, useParams } from 'react-router-dom';
import {
  checkpointsOfT2,
  findTask,
  initialFiles,
  type TerminalFile,
} from '../mocks/data';
import SqlWorkbench from '../components/SqlWorkbench';
import TerminalPane from '../components/TerminalPane';
import ErCanvas from '../components/ErCanvas';
import FilesPane from '../components/FilesPane';

function fmt(sec: number): string {
  const m = Math.floor(sec / 60);
  const s = sec % 60;
  return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}

export default function Attempt() {
  const { attemptId } = useParams();
  const navigate = useNavigate();
  const task = findTask('t2');
  const [status, setStatus] = useState<'in_progress' | 'grading'>('in_progress');
  const [remaining, setRemaining] = useState(45 * 60);
  const [files, setFiles] = useState<TerminalFile[]>(initialFiles);
  const [hintUsed, setHintUsed] = useState<Record<string, boolean>>({});
  const [connOpen, setConnOpen] = useState(false);

  useEffect(() => {
    if (status !== 'in_progress') return;
    const t = window.setInterval(() => setRemaining((r) => Math.max(0, r - 1)), 1000);
    return () => window.clearInterval(t);
  }, [status]);

  const addFile = (f: TerminalFile) => {
    setFiles((prev) => (prev.some((x) => x.path === f.path) ? prev : [...prev, f]));
  };

  const submit = () => {
    Modal.confirm({
      title: '提交评分',
      content: '提交后将冻结当前工作区与 ER 模型，不可再次编辑。确认提交？',
      okText: '确认提交',
      cancelText: '再检查一下',
      onOk: () => {
        setStatus('grading');
        message.loading({ content: '评分中…', key: 'grading', duration: 1.4 });
        window.setTimeout(() => {
          message.destroy('grading');
          navigate(`/attempts/${attemptId ?? '128'}/result`);
        }, 1500);
      },
    });
  };

  const brief = useMemo(
    () => (
      <Space direction="vertical" style={{ width: '100%' }} size="middle">
        <Alert
          type="info"
          showIcon
          message="任务说明"
          description={(task?.summary ?? '').replace('${invoices}', 'invoices')}
        />
        <Typography.Text strong>检查点（共 3 项，点击查看提示会扣除该检查点 50% 分值）</Typography.Text>
        {checkpointsOfT2.map((cp) => (
          <div key={cp.id} style={{ border: '1px solid #f0f0f0', borderRadius: 6, padding: 12 }}>
            <Space style={{ justifyContent: 'space-between', width: '100%' }}>
              <Typography.Text strong>{cp.title}</Typography.Text>
              <Space>
                <Tag>权重 {cp.weight}</Tag>
                {hintUsed[cp.id] ? (
                  <Tag color="orange">已使用提示</Tag>
                ) : (
                  <Button
                    size="small"
                    onClick={() =>
                      Modal.confirm({
                        title: '查看提示',
                        content: `使用提示后，该检查点通过时最高只能获得 50% 的权重分（原权重 ${cp.weight}）。确认查看？`,
                        okText: '查看提示',
                        cancelText: '取消',
                        onOk: () => setHintUsed((prev) => ({ ...prev, [cp.id]: true })),
                      })
                    }
                  >
                    查看提示
                  </Button>
                )}
              </Space>
            </Space>
            {hintUsed[cp.id] && (
              <Typography.Paragraph type="secondary" style={{ marginTop: 8, marginBottom: 0 }}>
                {cp.hint}
              </Typography.Paragraph>
            )}
          </div>
        ))}
      </Space>
    ),
    [task, hintUsed]
  );

  return (
    <div>
      <div className="attempt-header">
        <Typography.Text strong style={{ fontSize: 16 }}>
          {task?.title ?? '任务'} · attempt #{attemptId}
        </Typography.Text>
        <Tag color={status === 'grading' ? 'processing' : 'green'}>
          {status === 'grading' ? '评分中' : '进行中'}
        </Tag>
        <Space style={{ marginLeft: 'auto' }}>
          <Space>
            <ClockCircleOutlined style={{ color: remaining <= 600 ? '#FA8C16' : undefined }} />
            <Typography.Text style={{ color: remaining <= 600 ? '#FA8C16' : undefined }}>
              剩余 {fmt(remaining)}
            </Typography.Text>
          </Space>
          <Button icon={<ApiOutlined />} onClick={() => setConnOpen(true)}>
            连接信息
          </Button>
          <Button type="primary" onClick={submit} disabled={status !== 'in_progress'}>
            {status === 'grading' ? '评分中…' : '提交评分'}
          </Button>
        </Space>
      </div>

      {remaining <= 600 && status === 'in_progress' && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 12 }}
          message="剩余时间不足 10 分钟，到期将自动提交评分"
        />
      )}

      <Tabs
        defaultActiveKey="brief"
        items={[
          { key: 'brief', label: '任务说明', children: <div className="tab-pane">{brief}</div> },
          { key: 'sql', label: 'SQL 工作台', children: <div className="tab-pane"><SqlWorkbench /></div> },
          { key: 'terminal', label: '终端', children: <div className="tab-pane"><TerminalPane onNewFile={addFile} /></div> },
          { key: 'er', label: 'ER 建模', children: <div className="tab-pane"><ErCanvas /></div> },
          {
            key: 'files',
            label: `工作区文件（${files.length}）`,
            children: (
              <div className="tab-pane">
                <FilesPane files={files} />
              </div>
            ),
          },
        ]}
      />

      <Drawer title="连接信息" open={connOpen} onClose={() => setConnOpen(false)} width={380}>
        <Descriptions bordered column={1} size="small">
          <Descriptions.Item label="角色">primary</Descriptions.Item>
          <Descriptions.Item label="容器">dtp-a{attemptId ?? '128'}-primary</Descriptions.Item>
          <Descriptions.Item label="主机 / 网络">dtp-net-a{attemptId ?? '128'}（仅沙箱内可达）</Descriptions.Item>
          <Descriptions.Item label="账号">root（口令由平台托管，不在页面展示）</Descriptions.Item>
          <Descriptions.Item label="端口直连">未开启</Descriptions.Item>
        </Descriptions>
        <Typography.Paragraph type="secondary" style={{ marginTop: 12 }}>
          端口直连关闭时不提供宿主机端口；使用 SQL 工作台与终端即可操作数据库。
        </Typography.Paragraph>
      </Drawer>
    </div>
  );
}
