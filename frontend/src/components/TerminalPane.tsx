import { useCallback, useEffect, useRef, useState } from 'react';
import { Button, Space, Tag, Typography } from 'antd';
import { Terminal } from '@xterm/xterm';
import { FitAddon } from '@xterm/addon-fit';
import '@xterm/xterm/css/xterm.css';
import { postJson } from '../api';

const MAX_PASTE_BYTES = 64 * 1024;

export default function TerminalPane({
  attemptId,
  role,
  operable,
  onError,
}: {
  attemptId: number;
  role: string;
  operable: boolean;
  onError?: (msg: string) => void;
}) {
  const hostRef = useRef<HTMLDivElement | null>(null);
  const termRef = useRef<Terminal | null>(null);
  const fitRef = useRef<FitAddon | null>(null);
  const wsRef = useRef<WebSocket | null>(null);
  const onErrorRef = useRef(onError);
  onErrorRef.current = onError;
  const [connected, setConnected] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const disconnect = useCallback(() => {
    wsRef.current?.close();
    wsRef.current = null;
    setConnected(false);
  }, []);

  useEffect(() => {
    if (!operable || !hostRef.current) return;
    const term = new Terminal({
      cursorBlink: true,
      fontSize: 13,
      fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace',
      theme: { background: '#081A20', foreground: '#D8F4F6', cursor: '#5CE1E6' },
      scrollback: 2000,
    });
    const fit = new FitAddon();
    term.loadAddon(fit);
    term.open(hostRef.current);
    termRef.current = term;
    fitRef.current = fit;
    try {
      fit.fit();
    } catch {
      // 容器尚未完成布局
    }

    let cancelled = false;
    let ws: WebSocket | null = null;
    const sendResize = () => {
      if (ws && ws.readyState === WebSocket.OPEN) {
        ws.send(JSON.stringify({ type: 'resize', cols: term.cols, rows: term.rows }));
      }
    };
    const dataSub = term.onData((data) => {
      if (!ws || ws.readyState !== WebSocket.OPEN) return;
      if (new TextEncoder().encode(data).length > MAX_PASTE_BYTES) {
        setError('粘贴内容超过 64KB 上限，已忽略');
        onErrorRef.current?.('粘贴内容超过 64KB 上限');
        return;
      }
      ws.send(data);
    });
    const resizeSub = term.onResize(() => sendResize());

    const observer = new ResizeObserver(() => {
      try {
        fit.fit();
      } catch {
        // ignore
      }
    });
    observer.observe(hostRef.current);

    (async () => {
      try {
        const t = await postJson<{ ticket: string; role: string }>(`/api/v1/attempts/${attemptId}/terminal-ticket`, { role });
        if (cancelled) return;
        const proto = location.protocol === 'https:' ? 'wss' : 'ws';
        ws = new WebSocket(`${proto}://${location.host}/terminal/ws?ticket=${encodeURIComponent(t.ticket)}&role=${encodeURIComponent(t.role)}`);
        wsRef.current = ws;
        ws.onopen = () => {
          setConnected(true);
          setError(null);
          try {
            fit.fit();
          } catch {
            // ignore
          }
          ws?.send(JSON.stringify({ type: 'resize', cols: term.cols, rows: term.rows }));
          term.focus();
        };
        ws.onmessage = (ev) => term.write(String(ev.data));
        ws.onclose = () => {
          if (wsRef.current === ws) {
            wsRef.current = null;
            setConnected(false);
          }
        };
        ws.onerror = () => {
          setError('终端连接异常');
          setConnected(false);
        };
      } catch (e) {
        const msg = e instanceof Error ? e.message : '终端连接失败';
        setError(msg);
        onErrorRef.current?.(msg);
      }
    })();

    return () => {
      cancelled = true;
      observer.disconnect();
      dataSub.dispose();
      resizeSub.dispose();
      ws?.close();
      if (wsRef.current === ws) wsRef.current = null;
      term.dispose();
      termRef.current = null;
      fitRef.current = null;
      setConnected(false);
    };
  }, [attemptId, role, operable]);

  return (
    <Space direction="vertical" style={{ width: '100%' }} size={8}>
      <Space wrap>
        <Tag color={connected ? 'success' : 'default'}>{connected ? '已连接' : operable ? '未连接' : '不可用'}</Tag>
        <Tag>角色：{role}</Tag>
        <Typography.Text type="secondary">支持多行输入、复制粘贴（单次 ≤ 64KB），窗口大小自动适配</Typography.Text>
        {connected && (
          <Button size="small" onClick={disconnect}>
            断开
          </Button>
        )}
      </Space>
      {error && <Typography.Text type="warning">{error}</Typography.Text>}
      <div
        ref={hostRef}
        style={{
          width: '100%',
          height: 360,
          background: '#081A20',
          borderRadius: 6,
          padding: 8,
          overflow: 'hidden',
          opacity: operable ? 1 : 0.5,
        }}
      />
    </Space>
  );
}
