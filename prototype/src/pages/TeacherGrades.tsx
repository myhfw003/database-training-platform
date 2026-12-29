import { useState } from 'react';
import {
  Button,
  Card,
  Form,
  InputNumber,
  Input,
  Modal,
  Select,
  Space,
  Table,
  Tag,
  Typography,
  message,
} from 'antd';
import { DownloadOutlined, ReloadOutlined } from '@ant-design/icons';
import { gradeRows, type GradeRow } from '../mocks/data';

export default function TeacherGrades() {
  const [rows, setRows] = useState<GradeRow[]>(gradeRows);
  const [cls, setCls] = useState('软件技术2401');
  const [adjust, setAdjust] = useState<GradeRow | null>(null);
  const [form] = Form.useForm<{ score: number; reason: string }>();

  const exportCsv = () => {
    const header = '学号,姓名,任务,分数,是否通过,使用提示,提交时间';
    const body = rows
      .map((r) => [r.studentNo, r.name, r.attempt, r.score, r.passed ? '是' : '否', r.hintUsed ? '是' : '否', r.submittedAt].join(','))
      .join('\n');
    const blob = new Blob(['\uFEFF' + header + '\n' + body], { type: 'text/csv;charset=utf-8' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = `${cls}-成绩.csv`;
    a.click();
    URL.revokeObjectURL(a.href);
    message.success('已导出 CSV');
  };

  return (
    <div>
      <Space style={{ width: '100%', justifyContent: 'space-between', marginBottom: 12 }}>
        <Typography.Title level={4} style={{ margin: 0 }}>
          班级成绩表（教师端演示）
        </Typography.Title>
        <Space>
          <Select
            value={cls}
            onChange={setCls}
            style={{ width: 160 }}
            options={[
              { value: '软件技术2401', label: '软件技术2401' },
              { value: '软件技术2402', label: '软件技术2402' },
            ]}
          />
          <Button icon={<ReloadOutlined />} onClick={() => message.success('已重新评分（原型模拟）')}>
            重新评分
          </Button>
          <Button icon={<DownloadOutlined />} onClick={exportCsv}>
            导出 CSV
          </Button>
        </Space>
      </Space>

      <Card>
        <Table<GradeRow>
          rowKey="key"
          dataSource={rows}
          pagination={false}
          columns={[
            { title: '学号', dataIndex: 'studentNo', width: 130 },
            { title: '姓名', dataIndex: 'name', width: 100 },
            { title: '任务', dataIndex: 'attempt' },
            { title: '分数', dataIndex: 'score', width: 90, sorter: (a, b) => a.score - b.score },
            {
              title: '是否通过',
              width: 110,
              render: (_: unknown, r: GradeRow) =>
                r.passed ? <Tag color="success">通过</Tag> : <Tag color="warning">未通过</Tag>,
            },
            {
              title: '提示',
              width: 90,
              render: (_: unknown, r: GradeRow) => (r.hintUsed ? '已使用' : '未使用'),
            },
            { title: '提交时间', dataIndex: 'submittedAt', width: 130 },
            {
              title: '操作',
              width: 160,
              render: (_: unknown, r: GradeRow) => (
                <Space>
                  <Button size="small" type="link" onClick={() => { form.resetFields(); form.setFieldsValue({ score: r.score }); setAdjust(r); }}>
                    调分
                  </Button>
                  <Button size="small" type="link" onClick={() => message.info('原型：正式实现中打开评分明细（含 actual 与审计）')}>
                    明细
                  </Button>
                </Space>
              ),
            },
          ]}
        />

        <Typography.Paragraph type="secondary" style={{ marginTop: 12, marginBottom: 0 }}>
          班级通过率：{Math.round((rows.filter((r) => r.passed).length / rows.length) * 100)}% ·
          平均分：{Math.round(rows.reduce((s, r) => s + r.score, 0) / rows.length)} ·
          提示使用率：{Math.round((rows.filter((r) => r.hintUsed).length / rows.length) * 100)}%
        </Typography.Paragraph>
      </Card>

      <Modal
        open={adjust !== null}
        title={`调分 · ${adjust?.name ?? ''}`}
        onCancel={() => setAdjust(null)}
        onOk={() => {
          form
            .validateFields()
            .then((v) => {
              if (!adjust) return;
              setRows((prev) =>
                prev.map((r) =>
                  r.key === adjust.key ? { ...r, score: v.score, passed: v.score >= 60 } : r
                )
              );
              message.success('已调分并记录原因与操作人');
              setAdjust(null);
            })
            .catch(() => undefined);
        }}
      >
        <Form form={form} layout="vertical">
          <Form.Item label="新分数" name="score" rules={[{ required: true, message: '请输入分数' }]}>
            <InputNumber min={0} max={100} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item label="调分原因（必填）" name="reason" rules={[{ required: true, message: '请填写原因' }]}>
            <Input.TextArea rows={3} placeholder="如：复核发现索引校验使用了错误的数据库" />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
