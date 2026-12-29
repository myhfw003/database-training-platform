import type { ScenarioStep } from '../../mocks/data';

export type StepState = 'done' | 'active' | 'pending';

export default function ScenarioFlow({
  steps,
  states,
}: {
  steps: ScenarioStep[];
  states: StepState[];
}) {
  const color = (s: StepState) =>
    s === 'done' ? '#34d399' : s === 'active' ? '#4c8dff' : '#33496e';

  return (
    <div style={{ display: 'flex', alignItems: 'flex-start', gap: 0 }}>
      {steps.map((st, i) => {
        const state = states[i] ?? 'pending';
        const isLast = i === steps.length - 1;
        return (
          <div key={st.title} style={{ display: 'flex', flex: isLast ? '0 0 auto' : 1, minWidth: 0, maxWidth: isLast ? 200 : undefined }}>
            <div style={{ flex: '0 0 auto', width: Math.min(200, 100 / steps.length * 4) + '%', maxWidth: 190, minWidth: 96 }}>
              <div style={{ display: 'flex', alignItems: 'center' }}>
                <div
                  style={{
                    width: 30,
                    height: 30,
                    borderRadius: '50%',
                    display: 'grid',
                    placeItems: 'center',
                    fontSize: 12,
                    fontWeight: 600,
                    color: state === 'pending' ? '#7b8fae' : '#fff',
                    background: state === 'active' ? 'rgba(76,141,255,0.22)' : state === 'done' ? 'rgba(52,211,153,0.14)' : 'rgba(16,28,51,0.9)',
                    border: `1px solid ${color(state)}`,
                    boxShadow: state === 'active' ? '0 0 0 4px rgba(76,141,255,0.14)' : 'none',
                    flexShrink: 0,
                  }}
                >
                  {state === 'done' ? (
                    <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke={color(state)} strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round">
                      <path d="M5 12.5l4.5 4.5L19 7.5" />
                    </svg>
                  ) : (
                    i + 1
                  )}
                </div>
                <div
                  style={{
                    height: 1,
                    flex: 1,
                    minWidth: 12,
                    background:
                      state === 'done'
                        ? 'linear-gradient(90deg, rgba(52,211,153,0.6), rgba(76,141,255,0.5))'
                        : state === 'active'
                          ? 'linear-gradient(90deg, rgba(76,141,255,0.7), rgba(51,73,110,0.5))'
                          : '#23375a',
                  }}
                />
              </div>
              <div style={{ marginTop: 10, paddingRight: 14 }}>
                <div style={{ fontSize: 13.5, fontWeight: 600, color: state === 'pending' ? '#8da2c0' : '#e6edf7' }}>
                  {st.title}
                </div>
                <div style={{ fontSize: 12, lineHeight: 1.65, color: state === 'pending' ? '#64799a' : '#8da2c0', marginTop: 4 }}>
                  {st.desc}
                </div>
              </div>
            </div>
          </div>
        );
      })}
    </div>
  );
}
