import { useRef } from 'react';
import Editor, { loader, type OnMount } from '@monaco-editor/react';
import * as monaco from 'monaco-editor';
import editorWorker from 'monaco-editor/editor/editor.worker?worker';

// 离线打包：使用 npm 依赖内置的 Monaco 与本地 worker，不访问任何 CDN（01 N-16）
(self as unknown as { MonacoEnvironment: unknown }).MonacoEnvironment = {
  getWorker: () => new editorWorker(),
};
loader.config({ monaco });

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
        theme="vs-dark"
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
