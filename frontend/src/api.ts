export type UserDto = { id: number; username: string; displayName: string; isAdmin: boolean; interests: string[] };
export type TokenResponse = { accessToken: string; accessTokenExpiresAt: string; refreshToken: string; user: UserDto };

const ACCESS_KEY = 'dtp_access';
const REFRESH_KEY = 'dtp_refresh';
const USER_KEY = 'dtp_user';

export const auth = {
  get accessToken(): string | null {
    return localStorage.getItem(ACCESS_KEY);
  },
  get user(): UserDto | null {
    const raw = localStorage.getItem(USER_KEY);
    if (!raw) return null;
    try {
      return JSON.parse(raw) as UserDto;
    } catch {
      return null;
    }
  },
  save(resp: TokenResponse) {
    localStorage.setItem(ACCESS_KEY, resp.accessToken);
    localStorage.setItem(REFRESH_KEY, resp.refreshToken);
    localStorage.setItem(USER_KEY, JSON.stringify(resp.user));
  },
  updateUser(user: UserDto) {
    localStorage.setItem(USER_KEY, JSON.stringify(user));
  },
  clear() {
    localStorage.removeItem(ACCESS_KEY);
    localStorage.removeItem(REFRESH_KEY);
    localStorage.removeItem(USER_KEY);
  },
};

export class ApiError extends Error {
  status: number;
  errorCode: string;
  payload: unknown;
  constructor(status: number, errorCode: string, message: string, payload?: unknown) {
    super(message);
    this.status = status;
    this.errorCode = errorCode;
    this.payload = payload;
  }
}

async function tryRefresh(): Promise<boolean> {
  const refreshToken = localStorage.getItem(REFRESH_KEY);
  if (!refreshToken) return false;
  const resp = await fetch('/api/v1/auth/refresh', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ refreshToken }),
  });
  if (!resp.ok) return false;
  const data = (await resp.json()) as TokenResponse;
  auth.save(data);
  return true;
}

export async function api<T>(path: string, options: RequestInit = {}, retry = true): Promise<T> {
  const headers = new Headers(options.headers);
  if (!(options.body instanceof FormData) && options.body !== undefined) {
    headers.set('Content-Type', 'application/json');
  }
  const token = auth.accessToken;
  if (token) headers.set('Authorization', `Bearer ${token}`);

  const resp = await fetch(path, { ...options, headers });
  if (resp.status === 401 && retry && (await tryRefresh())) {
    return api<T>(path, options, false);
  }
  if (resp.status === 204) return undefined as T;
  const text = await resp.text();
  let data: unknown = null;
  if (text) {
    try {
      data = JSON.parse(text);
    } catch {
      data = text;
    }
  }
  if (!resp.ok) {
    const err = data as { errorCode?: string; message?: string } | null;
    throw new ApiError(resp.status, err?.errorCode ?? 'http_error', err?.message ?? `请求失败（HTTP ${resp.status}）`, data);
  }
  return data as T;
}

export function postJson<T>(path: string, body: unknown): Promise<T> {
  return api<T>(path, { method: 'POST', body: JSON.stringify(body ?? {}) });
}

export function putJson<T>(path: string, body: unknown): Promise<T> {
  return api<T>(path, { method: 'PUT', body: JSON.stringify(body ?? {}) });
}

// ---- 类型 ----

export type Scenario = {
  slug: string;
  name: string;
  description: string;
  seq: number;
  icon: string;
  labCount: number;
  myCompletedCount: number;
};

export type ScenarioRef = { slug: string; name: string };
export type MyStatus = { state: 'not_started' | 'in_progress' | 'completed'; completion: number };

export type TaskCard = {
  slug: string;
  title: string;
  summary: string;
  difficulty: number;
  estimatedMinutes: number;
  dbEngine: string;
  topology: string;
  tags: string[];
  scenario: ScenarioRef;
  my: MyStatus;
};

export type GuideContent = {
  enabled: boolean;
  background: string | null;
  prerequisites: string[];
  goals: string[];
};

export type CheckpointGuide = { goal: string | null; how: string | null; points: string[] };
export type HintLevels = { direction: boolean; method: boolean; answer: boolean };
export type HintLevel = 'direction' | 'method' | 'answer';

export type FeatureFlags = {
  onboardingEnabled: boolean;
  studyGuideEnabled: boolean;
  reviewEnabled: boolean;
};

export type TaskDetail = TaskCard & {
  knowledgePoints: string[];
  guide?: GuideContent;
  checkpoints: {
    id: string;
    title: string;
    weight: number;
    stage: string | null;
    hasHint: boolean;
    guide?: CheckpointGuide | null;
    hintLevels?: HintLevels;
  }[];
  stages: { id: string; title: string }[];
};

export type CaseEntry = {
  slug: string;
  title: string;
  symptom: string;
  faultId: string;
  taskSlug: string;
  scenario: ScenarioRef;
  difficulty: number;
};

export type AttemptInfo = {
  id: number;
  status: string;
  completion: number;
  queuePosition: number | null;
  deadlineAt: string;
  createdAt: string;
  startedAt: string | null;
  finishedAt: string | null;
  endReason: string | null;
  task: {
    slug: string;
    title: string;
    difficulty: number;
    estimatedMinutes: number;
    dbEngine: string;
    topology: string;
    scenario: ScenarioRef | null;
  } | null;
  containers: { role: string; state: string }[];
};

export type ProgressInfo = {
  attemptId: number;
  status: string;
  completion: number;
  hintPenalty: number;
  completionUpdatedAt: string | null;
  deadlineAt: string;
  guide?: GuideContent;
  checkpoints: {
    id: string;
    title: string;
    status: 'met' | 'unmet' | 'error';
    weight: number;
    contribution: number;
    hintUsed: boolean;
    hasHint: boolean;
    hint: string | null;
    hintLevels?: HintLevels;
    guide?: CheckpointGuide | null;
  }[];
  lastEvaluation: { seq: number; trigger: string; finishedAt: string; partial: boolean; error: string | null } | null;
};

export type HintResponse = {
  checkpointId: string;
  level: HintLevel;
  hint: string;
  hintUsed: boolean;
  penaltyApplied: boolean;
  hintPenalty: number;
  completion: number;
};

export type ReviewResponse = {
  attemptId: number;
  status: string;
  completion: number;
  endReason: string | null;
  knowledgePoints: string[];
  guide: GuideContent;
  review: { summary: string | null; reference: string | null; pitfalls: string[] } | null;
  checkpoints: {
    id: string;
    title: string;
    weight: number;
    status: 'met' | 'unmet' | 'error';
    hintUsed: boolean;
    guide?: CheckpointGuide | null;
  }[];
};

export type SqlExecResponse = {
  ok: boolean;
  columns: { name: string; type: string }[];
  rows: unknown[][];
  rowCount: number;
  truncated: boolean;
  rowsAffected: number | null;
  durationMs: number;
  error: { code: string; message: string; nativeCode: string | null } | null;
};

export const statusText: Record<string, string> = {
  queued: '排队中',
  provisioning: '环境准备中',
  ready: '就绪',
  active: '进行中',
  completed: '已完成',
  failed: '准备失败',
  expired: '已超时',
  cancelled: '已结束',
};

export const difficultyText = (d: number) => ['', '入门', '进阶', '中级', '高级', '专家'][d] ?? String(d);

export const engineText = (e: string): string =>
  e === 'both' ? 'MySQL / PostgreSQL' : e === 'mysql' ? 'MySQL' : e === 'postgresql' ? 'PostgreSQL' : e;
