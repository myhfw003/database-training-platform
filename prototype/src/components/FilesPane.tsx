import { App, Button, Space, Table, Typography } from 'antd';
import { DownloadOutlined } from '@ant-design/icons';
import type { TerminalFile } from '../mocks/data';

export default function FilesPane({ files }: { files: TerminalFile[] }) {
  const { message } = App.useApp();
  return (
    <div>
      <Typography.Paragraph type="secondary">
        工作区位于容器 /workspace，备份与导出文件放在这里；完成或结束时会记录文件清单与哈希。
      </Typography.Paragraph>
      <Table<TerminalFile>
        size="small"
        rowKey="path"
        pagination={false}
        dataSource={files}
        columns={[
          { title: '路径（相对 /workspace）', dataIndex: 'path', render: (v: string) => <Typography.Text code>{v}</Typography.Text> },
          { title: '大小', dataIndex: 'size', width: 120 },
          { title: '修改时间', dataIndex: 'modified', width: 120 },
          {
            title: '操作',
            width: 100,
            render: () => (
              <Space>
                <Button
                  size="small"
                  type="link"
                  icon={<DownloadOutlined />}
                  onClick={() => message.info('原型：正式实现中下载文件')}
                >
                  下载
                </Button>
              </Space>
            ),
          },
        ]}
      />
    </div>
  );
}
