import { useState } from 'react';
import {
  Alert,
  Button,
  Drawer,
  Input,
  List,
  Select,
  Space,
  Table,
  Typography,
} from 'antd';
import { CaretRightOutlined, ThunderboltOutlined } from '@ant-design/icons';
import { runMockSql, type SqlResult } from '../mocks/data';
import SqlFeedback from './diagrams/SqlFeedback';

interface RowRec {
  key: number;
  row: (string | number)[];
}

export default function SqlWorkbench({
  restored,
  onOperation,
}: {
  restored: boolean;
  onOperation: (sql: string, result: SqlResult) => void;
}) {
  const [role, setRole] = useState('primary');
  const [sql, setSql] = useState('SELECT COUNT(*) FROM invoices;');
  const [result, setResult] = useState<SqlResult | null>(null);
  const [lastExec, setLastExec] = useState('');
  const [history, setHistory] = useState<string[]>([]);
  const [historyOpen, setHistoryOpen] = useState(false);

  const execute = (text?: string) => {
    const target = (text ?? sql).trim();
    if (!target) return;
    const r = runMockSql(target, restored);
    setResult(r);
    setLastExec(target);
    setHistory((h) => [target, ...h].slice(0, 30));
    onOperation(target, r);
  };

  return (
    <div>
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: 12 }}>
        <Space>
          <span className="muted" style={{ fontSize: 12.5 }}>
            角色
          </span>
          <Select
            value={role}
            onChange={setRole}
            style={{ width: 170 }}
            options={[{ value: 'primary', label: 'primary · MySQL 8.4' }]}
          />
          <span className="dim" style={{ fontSize: 12 }}>
            只读语句不影响数据；DDL/DML 会立即生效 · 每次执行后自动判定
          </span>
        </Space>
        <Button onClick={() => setHistoryOpen(true)}>历史（{history.length}）</Button>
      </div>

      <div
        style={{
          border: '1px solid #1b3154',
          borderRadius: 10,
          overflow: 'hidden',
          background: '#071120',
        }}
      >
        <div
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            padding: '7px 12px',
            background: '#0c1a30',
            borderBottom: '1px solid #14233d',
          }}
        >
          <span className="mono" style={{ fontSize: 11.5, color: '#7d94b8' }}>
            query.sql · {role}
          </span>
          <span className="mono" style={{ fontSize: 11, color: '#4d6a94' }}>
            Ctrl + Enter 执行
          </span>
        </div>
        <Input.TextArea
          className="sql-textarea"
          variant="borderless"
          value={sql}
          onChange={(e) => setSql(e.target.value)}
          onKeyDown={(e) => {
            if ((e.ctrlKey || e.metaKey) && e.key === 'Enter') {
              e.preventDefault();
              execute();
            }
          }}
          autoSize={{ minRows: 5, maxRows: 12 }}
          placeholder="在此输入 SQL"
        />
      </div>

      <Space style={{ marginTop: 12 }}>
        <Button type="primary" icon={<CaretRightOutlined />} onClick={() => execute()}>
          执行（Ctrl+Enter）
        </Button>
        <Button
          icon={<ThunderboltOutlined />}
          onClick={() => {
            const plan = `EXPLAIN ${sql.replace(/;\s*$/, '')}`;
            execute(plan);
          }}
        >
          解释执行计划
        </Button>
      </Space>

      {result && (
        <div className="fade-up" style={{ marginTop: 14 }}>
          {result.error ? (
            <Alert type="error" showIcon message="执行失败" description={result.error} />
          ) : (
            <div className="panel">
              <div className="panel-head">
                <div className="panel-title">执行结果</div>
                <span className="mono dim" style={{ fontSize: 12 }}>
                  耗时 {result.elapsedMs} ms
                  {result.affected !== undefined ? ` · 影响 ${result.affected} 行` : ''}
                  {result.rows.length > 0 ? ` · 返回 ${result.rows.length} 行（前 500 行）` : ''}
                </span>
              </div>
              <div className="panel-body" style={{ paddingTop: 10 }}>
                {result.columns.length > 0 && (
                  <Table<RowRec>
                    size="small"
                    pagination={{ pageSize: 10, showSizeChanger: false }}
                    scroll={{ x: 'max-content' }}
                    dataSource={result.rows.map((row, i) => ({ key: i, row }))}
                    columns={result.columns.map((c, idx) => ({
                      title: c,
                      key: String(idx),
                      render: (_: unknown, rec: RowRec) => String(rec.row[idx] ?? 'NULL'),
                    }))}
                  />
                )}
              </div>
            </div>
          )}
          <SqlFeedback sql={lastExec} result={result} />
        </div>
      )}

      <Drawer title="SQL 历史（本次尝试）" open={historyOpen} onClose={() => setHistoryOpen(false)} width={480}>
        <List
          dataSource={history}
          locale={{ emptyText: '还没有执行过 SQL' }}
          renderItem={(item) => (
            <List.Item
              actions={[
                <Button
                  key="load"
                  size="small"
                  type="link"
                  onClick={() => {
                    setSql(item);
                    setHistoryOpen(false);
                  }}
                >
                  载入
                </Button>,
              ]}
            >
              <Typography.Text code style={{ whiteSpace: 'pre-wrap' }}>
                {item}
              </Typography.Text>
            </List.Item>
          )}
        />
      </Drawer>
    </div>
  );
}
