const KEY = 'dtp_user';

export function getUser(): string | null {
  return sessionStorage.getItem(KEY);
}

export function login(username: string): void {
  sessionStorage.setItem(KEY, username);
}

export function logout(): void {
  sessionStorage.removeItem(KEY);
}
