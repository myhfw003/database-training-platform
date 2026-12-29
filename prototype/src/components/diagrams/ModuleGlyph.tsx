import type { ModuleKind } from '../../mocks/data';

export default function ModuleGlyph({
  kind,
  size = 26,
  color = 'currentColor',
}: {
  kind: ModuleKind;
  size?: number;
  color?: string;
}) {
  const common = {
    width: size,
    height: size,
    viewBox: '0 0 24 24',
    fill: 'none',
    stroke: color,
    strokeWidth: 1.6,
    strokeLinecap: 'round' as const,
    strokeLinejoin: 'round' as const,
  };
  switch (kind) {
    case 'design':
      return (
        <svg {...common}>
          <rect x="3" y="4" width="7" height="6" rx="1.2" />
          <rect x="14" y="14" width="7" height="6" rx="1.2" />
          <path d="M10 7h2.5a1.5 1.5 0 0 1 1.5 1.5V14" />
          <path d="M14 17h-2.5A1.5 1.5 0 0 1 10 15.5V9" />
        </svg>
      );
    case 'seed':
      return (
        <svg {...common}>
          <rect x="3" y="5" width="18" height="4" rx="1" />
          <rect x="3" y="11" width="18" height="4" rx="1" />
          <rect x="3" y="17" width="10" height="3" rx="1" />
          <path d="M18 17v3M16.5 18.5h3" />
        </svg>
      );
    case 'backup':
      return (
        <svg {...common}>
          <ellipse cx="12" cy="6" rx="7" ry="2.6" />
          <path d="M5 6v6c0 1.4 3.1 2.6 7 2.6s7-1.2 7-2.6V6" />
          <path d="M12 15.5v5m0 0-2.2-2.2M12 20.5l2.2-2.2" />
        </svg>
      );
    case 'migrate':
      return (
        <svg {...common}>
          <ellipse cx="6" cy="8" rx="3.4" ry="1.6" />
          <path d="M2.6 8v6c0 .9 1.5 1.6 3.4 1.6s3.4-.7 3.4-1.6V8" />
          <ellipse cx="18" cy="16" rx="3.4" ry="1.6" />
          <path d="M14.6 16v-6.5M14.6 9.5h3.2" />
          <path d="M9.5 11.5h9.5m0 0-2.4-2.4m2.4 2.4-2.4 2.4" />
        </svg>
      );
    case 'perf':
      return (
        <svg {...common}>
          <path d="M4 16a8 8 0 1 1 16 0" />
          <path d="M12 16l4.2-4.8" />
          <circle cx="12" cy="16" r="1.4" />
          <path d="M5.5 19h13" />
        </svg>
      );
    case 'security':
      return (
        <svg {...common}>
          <path d="M12 3.5 19 6v5.2c0 4.2-2.8 7.4-7 8.8-4.2-1.4-7-4.6-7-8.8V6l7-2.5Z" />
          <circle cx="12" cy="11" r="1.6" />
          <path d="M12 12.6V15" />
        </svg>
      );
    case 'replication':
      return (
        <svg {...common}>
          <rect x="3" y="4" width="7" height="6" rx="1.2" />
          <rect x="14" y="14" width="7" height="6" rx="1.2" />
          <path d="M10 7h5a2 2 0 0 1 2 2v5" />
          <path d="M14 15h-5a2 2 0 0 1-2-2V9" />
          <path d="M17 14l-2-2m2 2-2 2M7 10l2 2m-2-2 2-2" />
        </svg>
      );
  }
}
