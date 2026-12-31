import { DatabaseOutlined } from '@ant-design/icons';

export default function BrandMark({ size = 36 }: { size?: number }) {
  return (
    <span className="brand-mark" style={{ width: size, height: size, fontSize: size * 0.5 }}>
      <DatabaseOutlined />
    </span>
  );
}
