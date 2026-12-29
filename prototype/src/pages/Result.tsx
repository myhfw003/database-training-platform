import { useState } from 'react';
import { Alert, Button, Card, Modal, Space, Statistic, Table, Tag, Typography } from 'antd';
import { CheckCircleOutlined, CloseCircleOutlined } from '@ant-design/icons';
import { useNavigate, useParams } from 'react-router-dom';
import { resultCheckpoints, type ResultCheckpoint } from '../mocks/data';

const passScore = Math.round(
  resultCheckpoints.reduce((s, c) => s + (c.passed ? c.weight * 100 : 0), 0)
);

export default function Result() {
  const navigate = useNavigate();
  const { attemptId } = useParams();
  const [hints, setHints] = useState<Record<string, boolean>>({});
  const [hintModal, setHintModal] = useState<ResultCheckpoint | null>(null);

  return (
    <div>
      <Card>
        <Space style={{ width: '100%', justifyContent: 'space-between', alignItems: 'flex-start' }}>
          <div>
            <Typography.Title level={4} style={{ marginTop: 0, marginBottom: 4 }}>
              评分结果 · 误删订单后的恢复
            </Typography.Title>
            <Typography.Text type="secondary">attempt #{attemptId} · 提交于 12-29 10:21</Typography.Text>
          </div>
          <Statistic title="总分" value={passScore} suffix="分" />
        </Space>

        <Alert
          style={{ margin: '12px 0 16px' }}
          type="success"
          showIcon
          message={
            passScore >= 60
              ? '任务已完成：没有 required 项失败，本任务判定为通过。'
              : '任务未通过：请根据未通过项的提示改进后重来。'
          }
        />

        <Table<ResultCheckpoint>
          size="middle"
          rowKey="id"
          pagination={false}
          dataSource={resultCheckpoints}
          columns={[
            {
              title: '检查点',
              dataIndex: 'title',
            },
            {
              title: '权重',
              dataIndex: 'weight',
              width: 90,
            },
            {
              title: '状态',
              width: 120,
              render: (_: unknown, r: ResultCheckpoint) =>
                r.passed ? (
                  <Tag icon={<CheckCircleOutlined />} color="success">
                    通过
                  </Tag>
                ) : (
                  <Tag icon={<CloseCircleOutlined />} color="error">
                    未通过
                  </Tag>
                ),
            },
            {
              title: '提示',
              width: 180,
              render: (_: unknown, r: ResultCheckpoint) =>
                r.passed ? (
                  <Button size="small" onClick={() => setHintModal(r)}>
                    查看说明
                  </Button>
                ) : (
                  <Button size="small" danger onClick={() => setHintModal(r)}>
                    查看提示
                  </Button>
                ),
            },
          ]}
        />

        <Space style={{ marginTop: 16 }}>
          <Button onClick={() => navigate('/courses')}>返回任务列表</Button>
          <Button type="primary" onClick={() => navigate('/tasks/t2')}>
            重来
          </Button>
        </Space>
      </Card>

      <Modal
        open={hintModal !== null}
        title={`提示 · ${hintModal?.title ?? ''}`}
        onCancel={() => setHintModal(null)}
        footer={<Button onClick={() => setHintModal(null)}>知道了</Button>}
      >
        <Typography.Paragraph>{hintModal?.hint}</Typography.Paragraph>
        {hintModal && !hintModal.passed && hints[hintModal.id] === undefined && (
          <Typography.Text type="secondary" onClick={() => setHints((p) => ({ ...p, [hintModal.id]: true }))}>
            已展示提示
          </Typography.Text>
        )}
      </Modal>
    </div>
  );
}
