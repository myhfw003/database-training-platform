import { Card, Col, Row, Space, Tag, Typography, Rate, Alert } from 'antd';
import { LockOutlined, PlayCircleOutlined, CheckCircleOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { chapters, type TaskCard } from '../mocks/data';

function statusTag(t: TaskCard) {
  switch (t.status) {
    case 'done':
      return <Tag color="green">已完成 {t.score} 分</Tag>;
    case 'in_progress':
      return <Tag color="blue">进行中</Tag>;
    case 'failed':
      return <Tag color="orange">未通过</Tag>;
    default:
      return <Tag>未开始</Tag>;
  }
}

export default function Courses() {
  const navigate = useNavigate();

  return (
    <div>
      <Typography.Title level={4} style={{ marginTop: 0 }}>
        我的课程：数据库应用基础
      </Typography.Title>
      {chapters.map((ch) => (
        <div key={ch.id} style={{ marginBottom: 24 }}>
          <Space style={{ marginBottom: 12 }}>
            <Typography.Title level={5} style={{ margin: 0 }}>
              {ch.title}
            </Typography.Title>
            {ch.locked ? (
              <Tag icon={<LockOutlined />} color="default">
                已锁定
              </Tag>
            ) : (
              <Tag color="blue">已解锁</Tag>
            )}
          </Space>

          {ch.locked ? (
            <Alert
              type="info"
              showIcon
              icon={<LockOutlined />}
              message="完成前置章节后解锁"
              description={ch.lockedReason}
            />
          ) : (
            <Row gutter={[16, 16]}>
              {ch.tasks.map((t) => (
                <Col key={t.id} xs={24} md={12} lg={8}>
                  <Card
                    hoverable
                    onClick={() => navigate(`/tasks/${t.id}`)}
                    actions={[
                      <Space key="go">
                        {t.status === 'done' ? <CheckCircleOutlined /> : <PlayCircleOutlined />}
                        {t.status === 'done' ? '查看' : '进入任务'}
                      </Space>,
                    ]}
                  >
                    <Typography.Text strong>{t.title}</Typography.Text>
                    <div style={{ margin: '6px 0 8px' }}>
                      <Space size={4}>
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          难度
                        </Typography.Text>
                        <Rate disabled value={t.difficulty} style={{ fontSize: 12 }} />
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {t.minutes} 分钟
                        </Typography.Text>
                      </Space>
                    </div>
                    <Space>{statusTag(t)}</Space>
                  </Card>
                </Col>
              ))}
            </Row>
          )}
        </div>
      ))}
    </div>
  );
}
