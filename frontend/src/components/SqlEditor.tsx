import { useRef } from 'react';
import Editor, { loader, type OnMount } from '@monaco-editor/react';
import * as monaco from 'monaco-editor';
import editorWorker from 'monaco-editor/editor/editor.worker?worker';

// 离线打包：使用 npm 依赖内置的 Monaco 与本地 worker，不访问任何 CDN（01 N-16）
(self as unknown as { MonacoEnvironment: unknown }).MonacoEnvironment = {
  getWorker: () => new editorWorker(),
};
loader.config({ monaco });

// 与平台浅青色主色调一致的 SQL 编辑器主题
monaco.editor.defineTheme('dtp-teal', {
  base: 'vs-dark',
  inherit: true,
  rules: [
    { token: 'comment', foreground: '5E8C8F', fontStyle: 'italic' },
    { token: 'keyword', foreground: '5CE1E6' },
    { token: 'string', foreground: 'A5E8C5' },
    { token: 'number', foreground: 'F2B84B' },
    { token: 'operator', foreground: '9EC5CE' },
    { token: 'type', foreground: '8FD3E0' },
    { token: 'delimiter', foreground: '9EC5CE' },
  ],
  colors: {
    'editor.background': '#081A20',
    'editor.foreground': '#D8F4F6',
    'editorLineNumber.foreground': '#4F7A82',
    'editorLineNumber.activeForeground': '#9EC5CE',
    'editor.lineHighlightBackground': '#0E2A32',
    'editor.selectionBackground': '#1B5C66',
    'editorCursor.foreground': '#5CE1E6',
    'editorWidget.background': '#0B2129',
    'editorSuggestWidget.background': '#0B2129',
    'editorSuggestWidget.selectedBackground': '#123B45',
    'input.background': '#0B2129',
    'dropdown.background': '#0B2129',
    'scrollbarSlider.background': '#1B455180',
    'scrollbarSlider.hoverBackground': '#2A6270',
  },
});

export default function SqlEditor({
  value,
  onChange,
  onExecute,
  height = 220,
  readOnly = false,
}: {
  value: string;
  onChange: (value: string) => void;
  onExecute?: () => void;
  height?: number | string;
  readOnly?: boolean;
}) {
  const executeRef = useRef(onExecute);
  executeRef.current = onExecute;

  const onMount: OnMount = (editor, m) => {
    editor.addCommand(m.KeyMod.CtrlCmd | m.KeyCode.Enter, () => executeRef.current?.());
  };

  return (
    <div style={{ border: '1px solid rgba(255,255,255,0.12)', borderRadius: 6, overflow: 'hidden' }}>
      <Editor
        height={height}
        language="sql"
        theme="dtp-teal"
        value={value}
        onChange={(v) => onChange(v ?? '')}
        onMount={onMount}
        loading="SQL 编辑器加载中…"
        options={{
          readOnly,
          minimap: { enabled: false },
          fontSize: 13,
          lineNumbers: 'on',
          scrollBeyondLastLine: false,
          automaticLayout: true,
          wordWrap: 'on',
          tabSize: 2,
          scrollbar: { verticalScrollbarSize: 8, horizontalScrollbarSize: 8 },
        }}
      />
    </div>
  );
}
