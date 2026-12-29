import { useEffect, useRef, useState } from 'react';
import { Space, Tag, Typography } from 'antd';
import { runMockCommand, type TerminalFile } from '../mocks/data';
import BackupFlow from './diagrams/BackupFlow';

const PROMPT = '[student@dtp-primary /workspace]$ ';

export default function TerminalPane({
  restored,
  onNewFile,
  onOperation,
}: {
  restored: boolean;
  onNewFile: (f: TerminalFile) => void;
  onOperation: (cmd: string) => void;
}) {
  const [lines, setLines] = useState<string[]>([
    'DTP toolbox 原型终端（输出为模拟结果）',
    '输入 help 查看可用命令；示例：mysqldump -u root -p app invoices > /workspace/backup/invoices.sql',
    '还原示例：mysql -u root -p app < /workspace/backup/invoices.sql',
    '',
  ]);
  const [input, setInput] = useState('');
  const [backups, setBackups] = useState<TerminalFile[]>([]);
  const boxRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (boxRef.current) boxRef.current.scrollTop = boxRef.current.scrollHeight;
  }, [lines]);

  const submit = () => {
    const cmd = input;
    setInput('');
    const next = [...lines, `${PROMPT}${cmd}`];
    const { output, newFile } = runMockCommand(cmd, restored);
    onOperation(cmd);
    if (output) next.push(...output.split('\n'));
    setLines(next);
    if (newFile) {
      onNewFile(newFile);
      setBackups((b) => (b.some((x) => x.path === newFile.path) ? b : [...b, newFile]));
    }
  };

  return (
    <div>
      <Space style={{ marginBottom: 10 }} wrap>
        <Typography.Text type="secondary">角色</Typography.Text>
        <Tag color="blue">primary</Tag>
        <Typography.Text type="secondary">容器 dtp-a128-primary</Typography.Text>
        <span className="feature-chip">工具箱：mysql / mysqldump / psql / pg_dump</span>
      </Space>
      <div className="terminal" ref={boxRef}>
        {lines.join('\n')}
      </div>
      <div className="terminal-input-line">
        <span className="prompt">{PROMPT}</span>
        <input
          value={input}
          onChange={(e) => setInput(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') submit();
          }}
          maxLength={65536}
          placeholder="输入命令后回车"
        />
      </div>
      {backups.map((f) => (
        <BackupFlow key={f.path} file={f} />
      ))}
    </div>
  );
}
