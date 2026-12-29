import { useEffect, useState } from 'react';
import { Card, Descriptions, Tag, Typography } from 'antd';

type Info = { product: string; service: string; version: string };
type Health = { service: string; status: string; timestamp: string };

// M0 骨架页：只验证前端可构建、可经 nginx 访问 API；M1 起替换为场景广场与登录页
export default function App() {
  const [info, setInfo] = useState<Info | null>(null);
  const [health, setHealth] = useState<Health | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const [infoRes, healthRes] = await Promise.all([
          fetch('/api/v1/info'),
          fetch('/healthz'),
        ]);
        if (!infoRes.ok) throw new Error(`/api/v1/info HTTP ${infoRes.status}`);
        const infoJson = (await infoRes.json()) as Info;
        const healthJson = (await healthRes.json()) as Health;
        if (!cancelled) {
          setInfo(infoJson);
          setHealth(healthJson);
        }
      } catch (e) {
        if (!cancelled) setError(e instanceof Error ? e.message : String(e));
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  return (
    <div style={{ minHeight: '100%', display: 'grid', placeItems: 'center', padding: 24 }}>
      <Card style={{ width: 520 }} title="数据库训练平台">
        <Typography.Paragraph type="secondary">
          前端骨架（M0）。完整界面将在 M1 起按 docs/09 实现，交互与图示可先参考 prototype/。
        </Typography.Paragraph>
        {error && <Tag color="error">API 不可达：{error}</Tag>}
        {info && health && (
          <Descriptions column={1} size="small" style={{ marginTop: 16 }}>
            <Descriptions.Item label="产品">{info.product}</Descriptions.Item>
            <Descriptions.Item label="版本">{info.version}</Descriptions.Item>
            <Descriptions.Item label="健康状态">
              <Tag color={health.status === 'Healthy' ? 'success' : 'warning'}>{health.status}</Tag>
            </Descriptions.Item>
          </Descriptions>
        )}
      </Card>
    </div>
  );
}
