import { useEffect, useRef, useState } from 'react';
import { Space, Tag, Typography } from 'antd';
import { runMockCommand, type TerminalFile } from '../mocks/data';

const PROMPT = '[student@dtp-primary /workspace]$ ';

export default function TerminalPane({ onNewFile }: { onNewFile: (f: TerminalFile) => void }) {
  const [lines, setLines] = useState<string[]>([
    'DTP toolbox 原型终端（输出为模拟结果）',
    '输入 help 查看可用命令；示例：mysqldump -u root -p app invoices > /workspace/backup/invoices.sql',
    '',
  ]);
  const [input, setInput] = useState('');
  const boxRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (boxRef.current) boxRef.current.scrollTop = boxRef.current.scrollHeight;
  }, [lines]);

  const submit = () => {
    const cmd = input;
    setInput('');
    const next = [...lines, `${PROMPT}${cmd}`];
    const { output, newFile } = runMockCommand(cmd);
    if (output) next.push(...output.split('\n'));
    setLines(next);
    if (newFile) onNewFile(newFile);
  };

  return (
    <div>
      <Space style={{ marginBottom: 10 }}>
        <Typography.Text type="secondary">角色</Typography.Text>
        <Tag color="blue">primary</Tag>
        <Typography.Text type="secondary">容器 dtp-a128-primary</Typography.Text>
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
    </div>
  );
}
