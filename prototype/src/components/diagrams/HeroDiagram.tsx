export default function HeroDiagram() {
  return (
    <svg
      viewBox="0 0 580 340"
      width="100%"
      style={{ maxWidth: 600, display: 'block' }}
      role="img"
      aria-label="数据库沙箱与校验流程示意"
    >
      <defs>
        <linearGradient id="hero-db" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stopColor="#3b82f6" stopOpacity="0.9" />
          <stop offset="100%" stopColor="#1d4ed8" stopOpacity="0.55" />
        </linearGradient>
        <linearGradient id="hero-panel" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" stopColor="#15264a" stopOpacity="0.95" />
          <stop offset="100%" stopColor="#0a1428" stopOpacity="0.95" />
        </linearGradient>
        <radialGradient id="hero-glow" cx="50%" cy="50%" r="50%">
          <stop offset="0%" stopColor="#4c8dff" stopOpacity="0.35" />
          <stop offset="100%" stopColor="#4c8dff" stopOpacity="0" />
        </radialGradient>
        <pattern id="hero-grid" width="26" height="26" patternUnits="userSpaceOnUse">
          <path d="M26 0H0V26" fill="none" stroke="#1c3154" strokeWidth="1" opacity="0.55" />
        </pattern>
      </defs>

      <rect x="0" y="0" width="580" height="340" rx="18" fill="url(#hero-grid)" opacity="0.6" />
      <rect x="0" y="0" width="580" height="340" rx="18" fill="none" stroke="#1f3354" strokeWidth="1.2" />
      <circle cx="300" cy="170" r="150" fill="url(#hero-glow)" />

      {/* 用户会话窗口 */}
      <g>
        <rect x="22" y="96" width="140" height="112" rx="10" fill="url(#hero-panel)" stroke="#27426d" />
        <rect x="22" y="96" width="140" height="22" rx="10" fill="#152b4d" />
        <circle cx="36" cy="107" r="3" fill="#fb7185" />
        <circle cx="47" cy="107" r="3" fill="#fbbf24" />
        <circle cx="58" cy="107" r="3" fill="#34d399" />
        <text x="34" y="134" fill="#8da2c0" fontSize="10" fontFamily="Consolas, monospace">
          SELECT COUNT(*)
        </text>
        <text x="34" y="150" fill="#8da2c0" fontSize="10" fontFamily="Consolas, monospace">
          FROM invoices;
        </text>
        <rect x="34" y="164" width="70" height="18" rx="4" fill="#12365f" />
        <text x="42" y="177" fill="#7dd3fc" fontSize="10" fontFamily="Consolas, monospace">
          528 rows
        </text>
        <text x="22" y="226" fill="#64799a" fontSize="11">
          你的会话：SQL 工作台 / 终端
        </text>
      </g>

      {/* 沙箱数据库节点 */}
      <g>
        <rect x="200" y="70" width="180" height="200" rx="14" fill="url(#hero-panel)" stroke="#2f5fae" strokeWidth="1.4" />
        <text x="216" y="94" fill="#9fb8dd" fontSize="11" fontFamily="Consolas, monospace">
          dtp-a128-primary
        </text>
        <ellipse cx="290" cy="138" rx="52" ry="14" fill="url(#hero-db)" />
        <path d="M238 138v58c0 8 23 14 52 14s52-6 52-14v-58" fill="url(#hero-db)" opacity="0.85" />
        <path d="M238 158c0 8 23 14 52 14s52-6 52-14" fill="none" stroke="#93c5fd" strokeOpacity="0.45" />
        <path d="M238 178c0 8 23 14 52 14s52-6 52-14" fill="none" stroke="#93c5fd" strokeOpacity="0.45" />
        <text x="290" y="136" textAnchor="middle" fill="#eff6ff" fontSize="13" fontWeight="700">
          MySQL 8.4
        </text>
        <rect x="220" y="226" width="140" height="30" rx="8" fill="rgba(251,191,36,0.12)" stroke="rgba(251,191,36,0.5)" />
        <circle cx="236" cy="241" r="4" fill="#fbbf24" className="pulse-dot" />
        <text x="246" y="245" fill="#fcd34d" fontSize="10.5">
          故障：DELETE 无 WHERE
        </text>
      </g>

      {/* 连接线：会话 → 数据库 */}
      <path
        d="M162 152H198"
        fill="none"
        stroke="#4c8dff"
        strokeWidth="1.6"
        className="flow-dash"
      />
      <path d="M194 148l6 4-6 4" fill="none" stroke="#4c8dff" strokeWidth="1.6" />

      {/* 右侧：备份与校验 */}
      <g>
        <rect x="418" y="54" width="140" height="86" rx="10" fill="url(#hero-panel)" stroke="#27426d" />
        <text x="432" y="76" fill="#9fb8dd" fontSize="11">
          备份产物
        </text>
        <text x="432" y="96" fill="#7dd3fc" fontSize="10" fontFamily="Consolas, monospace">
          backup/invoices.sql
        </text>
        <rect x="432" y="108" width="96" height="18" rx="4" fill="#12365f" />
        <text x="440" y="121" fill="#8da2c0" fontSize="10" fontFamily="Consolas, monospace">
          48.2 KB · 528 行
        </text>

        <rect x="418" y="158" width="140" height="86" rx="10" fill="url(#hero-panel)" stroke="#27426d" />
        <text x="432" y="180" fill="#9fb8dd" fontSize="11">
          实时校验
        </text>
        <circle cx="438" cy="200" r="6" fill="none" stroke="#34d399" strokeWidth="1.6" />
        <path d="M435 200l2.2 2.2 4-4.4" fill="none" stroke="#34d399" strokeWidth="1.6" />
        <text x="450" y="204" fill="#a7f3d0" fontSize="10.5">
          备份文件存在
        </text>
        <circle cx="438" cy="222" r="6" fill="none" stroke="#34d399" strokeWidth="1.6" />
        <path d="M435 222l2.2 2.2 4-4.4" fill="none" stroke="#34d399" strokeWidth="1.6" />
        <text x="450" y="226" fill="#a7f3d0" fontSize="10.5">
          行数已恢复
        </text>
      </g>

      <path d="M380 152h34v-40h2" fill="none" stroke="#38bdf8" strokeWidth="1.6" className="flow-dash" />
      <path d="M382 152c18 0 18 44 34 44h2" fill="none" stroke="#8b5cf6" strokeWidth="1.4" strokeDasharray="3 5" />
      <path d="M414 108l4 4 4-4M414 196l4-4 4 4" fill="none" stroke="#38bdf8" strokeWidth="1.6" />

      {/* 顶部小节点 */}
      <g opacity="0.9">
        <rect x="64" y="40" width="104" height="30" rx="15" fill="#0f1d36" stroke="#27426d" />
        <circle cx="80" cy="55" r="3.5" fill="#38bdf8" />
        <text x="90" y="59" fill="#9fb8dd" fontSize="10.5">
          binlog 已开启
        </text>
        <rect x="420" y="280" width="120" height="30" rx="15" fill="#0f1d36" stroke="#27426d" />
        <circle cx="436" cy="295" r="3.5" fill="#a78bfa" />
        <text x="446" y="299" fill="#9fb8dd" fontSize="10.5">
          沙箱按任务隔离
        </text>
      </g>
    </svg>
  );
}
