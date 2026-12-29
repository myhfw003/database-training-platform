import { useCallback, useState } from 'react';
import {
  Background,
  Controls,
  ReactFlow,
  addEdge,
  useEdgesState,
  useNodesState,
  type Connection,
  type Edge,
  type Node,
} from '@xyflow/react';
import { App, Button, Card, Input, Modal, Radio, Space, Typography } from 'antd';
import { ImportOutlined, PlusOutlined } from '@ant-design/icons';

interface Attr {
  name: string;
  type: string;
  kind?: 'pk' | 'fk';
}

const INITIAL_ENTITIES: Record<string, { name: string; attrs: Attr[] }> = {
  e1: {
    name: 'customers',
    attrs: [
      { name: 'id', type: 'bigint', kind: 'pk' },
      { name: 'name', type: 'varchar(64)' },
      { name: 'phone', type: 'varchar(20)' },
    ],
  },
  e2: {
    name: 'invoices',
    attrs: [
      { name: 'id', type: 'bigint', kind: 'pk' },
      { name: 'customer_id', type: 'bigint', kind: 'fk' },
      { name: 'amount', type: 'decimal(10,2)' },
      { name: 'status', type: 'varchar(16)' },
    ],
  },
  e3: {
    name: 'invoice_items',
    attrs: [
      { name: 'id', type: 'bigint', kind: 'pk' },
      { name: 'invoice_id', type: 'bigint', kind: 'fk' },
      { name: 'product', type: 'varchar(64)' },
      { name: 'qty', type: 'int' },
    ],
  },
};

function labelOf(name: string, attrs: Attr[]): string {
  return `${name} (${attrs.map((a) => a.name).join(', ')})`;
}

function mapType(t: string, dialect: 'mysql' | 'postgresql'): string {
  const m = t.match(/^(\w+)(?:\((.*)\))?$/);
  if (!m) return t;
  const base = m[1].toLowerCase();
  const args = m[2];
  const wrap = (n: string) => (args ? `${n}(${args})` : n);
  if (dialect === 'mysql') {
    if (base === 'varchar') return wrap('VARCHAR');
    if (base === 'decimal') return wrap('DECIMAL');
    if (base === 'int') return 'INT';
    if (base === 'bigint') return 'BIGINT';
    return t.toUpperCase();
  }
  if (base === 'varchar') return wrap('character varying');
  if (base === 'decimal') return wrap('numeric');
  if (base === 'int') return 'integer';
  if (base === 'bigint') return 'bigint';
  return t;
}

function buildDdl(
  entities: Record<string, { name: string; attrs: Attr[] }>,
  dialect: 'mysql' | 'postgresql'
): string {
  return Object.values(entities)
    .map(({ name, attrs }) => {
      const cols = attrs.map((a) => {
        const pk = a.kind === 'pk' ? ' PRIMARY KEY' : '';
        return `  ${a.name} ${mapType(a.type, dialect)}${pk}`;
      });
      return `CREATE TABLE ${name} (\n${cols.join(',\n')}\n);`;
    })
    .join('\n\n');
}

export default function ErCanvas() {
  const { message } = App.useApp();
  const [entities, setEntities] = useState(INITIAL_ENTITIES);
  const [nodes, setNodes, onNodesChange] = useNodesState<Node>([
    { id: 'e1', className: 'er-node', position: { x: 20, y: 60 }, data: { label: labelOf('customers', INITIAL_ENTITIES.e1.attrs) } },
    { id: 'e2', className: 'er-node', position: { x: 320, y: 40 }, data: { label: labelOf('invoices', INITIAL_ENTITIES.e2.attrs) } },
    { id: 'e3', className: 'er-node', position: { x: 620, y: 120 }, data: { label: labelOf('invoice_items', INITIAL_ENTITIES.e3.attrs) } },
  ]);
  const [edges, setEdges, onEdgesChange] = useEdgesState<Edge>([
    { id: 'r1', source: 'e1', target: 'e2', label: '1:N' },
    { id: 'r2', source: 'e2', target: 'e3', label: '1:N' },
  ]);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [dialect, setDialect] = useState<'mysql' | 'postgresql'>('mysql');
  const [ddl, setDdl] = useState<string | null>(null);

  const onConnect = useCallback(
    (c: Connection) => setEdges((es) => addEdge({ ...c, label: '1:N' }, es)),
    [setEdges]
  );

  const rename = (id: string, name: string) => {
    const attrs = entities[id]?.attrs ?? [];
    setEntities((prev) => ({ ...prev, [id]: { name, attrs } }));
    setNodes((ns) =>
      ns.map((n) => (n.id === id ? { ...n, data: { label: labelOf(name, attrs) } } : n))
    );
  };

  const addEntity = () => {
    const id = `e${Date.now()}`;
    const name = `new_table_${Object.keys(entities).length + 1}`;
    const attrs: Attr[] = [{ name: 'id', type: 'bigint', kind: 'pk' }];
    setEntities((prev) => ({ ...prev, [id]: { name, attrs } }));
    setNodes((ns) => [
      ...ns,
      {
        id,
        className: 'er-node',
        position: { x: 60 + ((ns.length * 180) % 480), y: 260 },
        data: { label: labelOf(name, attrs) },
      },
    ]);
    setSelectedId(id);
  };

  const importFromDb = () => {
    if (entities.e4) {
      message.info('已经导入过表结构（原型演示只导入一次）');
      return;
    }
    const id = 'e4';
    const name = 'shipments';
    const attrs: Attr[] = [
      { name: 'id', type: 'bigint', kind: 'pk' },
      { name: 'invoice_id', type: 'bigint', kind: 'fk' },
      { name: 'tracking_no', type: 'varchar(32)' },
    ];
    setEntities((prev) => ({ ...prev, [id]: { name, attrs } }));
    setNodes((ns) => [
      ...ns,
      { id, className: 'er-node', position: { x: 340, y: 300 }, data: { label: labelOf(name, attrs) } },
    ]);
    setEdges((es) => [...es, { id: 'r3', source: 'e2', target: 'e4', label: '1:N' }]);
    message.success('已从数据库导入 1 张表：shipments');
  };

  const selected = selectedId ? entities[selectedId] : undefined;

  return (
    <div>
      <Space style={{ marginBottom: 10, width: '100%', justifyContent: 'space-between' }}>
        <Space>
          <Button icon={<PlusOutlined />} onClick={addEntity}>
            添加实体
          </Button>
          <Button icon={<ImportOutlined />} onClick={importFromDb}>
            从数据库导入
          </Button>
          <Typography.Text type="secondary">点击节点查看属性，拖动连线建立关系</Typography.Text>
        </Space>
        <Space>
          <Radio.Group
            value={dialect}
            onChange={(e) => setDialect(e.target.value as 'mysql' | 'postgresql')}
            optionType="button"
            size="small"
            options={[
              { label: 'MySQL', value: 'mysql' },
              { label: 'PostgreSQL', value: 'postgresql' },
            ]}
          />
          <Button type="primary" onClick={() => setDdl(buildDdl(entities, dialect))}>
            生成 DDL 预览
          </Button>
        </Space>
      </Space>

      <div style={{ display: 'flex', gap: 12 }}>
        <div style={{ flex: 1, height: 460, border: '1px solid var(--line)', borderRadius: 10, overflow: 'hidden', background: '#081226' }}>
          <ReactFlow
            nodes={nodes}
            edges={edges}
            onNodesChange={onNodesChange}
            onEdgesChange={onEdgesChange}
            onConnect={onConnect}
            onNodeClick={(_, n) => setSelectedId(n.id)}
            onPaneClick={() => setSelectedId(null)}
            fitView
          >
            <Background color="#1b3154" gap={26} />
            <Controls />
          </ReactFlow>
        </div>
        <Card size="small" title="属性" style={{ width: 260 }}>
          {selected && selectedId ? (
            <Space direction="vertical" style={{ width: '100%' }}>
              <Typography.Text type="secondary">表名</Typography.Text>
              <Input
                value={selected.name}
                onChange={(e) => rename(selectedId, e.target.value)}
              />
              <Typography.Text type="secondary" style={{ marginTop: 8 }}>
                字段
              </Typography.Text>
              {selected.attrs.map((a) => (
                <Space key={a.name} style={{ width: '100%', justifyContent: 'space-between' }}>
                  <Typography.Text>
                    {a.name}
                    {a.kind === 'pk' ? ' [主键]' : a.kind === 'fk' ? ' [外键]' : ''}
                  </Typography.Text>
                  <Typography.Text code>{a.type}</Typography.Text>
                </Space>
              ))}
            </Space>
          ) : (
            <Typography.Text type="secondary">在画布上点击一个实体查看属性</Typography.Text>
          )}
        </Card>
      </div>

      <Modal
        open={ddl !== null}
        title={`DDL 预览（${dialect === 'mysql' ? 'MySQL' : 'PostgreSQL'}）`}
        onCancel={() => setDdl(null)}
        footer={
          <Space>
            <Button onClick={() => setDdl(null)}>关闭</Button>
            <Button type="primary" onClick={() => message.success('原型：正式实现中将在沙箱执行')}>
              在沙箱执行
            </Button>
          </Space>
        }
        width={640}
      >
        <pre className="mono" style={{ background: '#071120', color: '#cfe0ff', border: '1px solid #1b3154', padding: 12, borderRadius: 8, maxHeight: 360, overflow: 'auto' }}>
          {ddl}
        </pre>
      </Modal>
    </div>
  );
}
