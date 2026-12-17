import { ApiError, readApiError } from '../api/errors';

/** The subset of localStorage the session needs. */
export interface KeyValueStore {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

interface Tokens {
  accessToken: string;
  refreshToken: string;
  /** When the access token expires, in milliseconds since the epoch. */
  expiresAt: number;
}

interface AccessTokenResponse {
  accessToken: string;
  expiresIn: number;
  refreshToken: string;
}

export interface AuthSessionOptions {
  fetch: typeof fetch;
  store: KeyValueStore;
  now: () => number;
}

const storageKey = 'videoprocessor.tokens';

/** Refresh this long before the access token expires, so it doesn't expire on the way to the Api. */
const expiryMargin = 60 * 1000;

/**
 * The User's bearer tokens from ASP.NET Core Identity: stored across page loads, sent with authorized requests,
 * and refreshed when they expire or the Api refuses them. A refused refresh logs the User out.
 */
export class AuthSession {
  private tokens: Tokens | null;
  private refreshing: Promise<boolean> | null = null;
  private readonly listeners = new Set<() => void>();

  constructor(private readonly options: AuthSessionOptions) {
    this.tokens = load(options.store);
  }

  isLoggedIn(): boolean {
    return this.tokens !== null;
  }

  /** Calls the listener whenever the User logs in or out. Returns a function that unsubscribes. */
  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  async register(email: string, password: string): Promise<void> {
    const response = await this.postJson('/api/auth/register', { email, password });
    if (!response.ok) {
      throw await readApiError(response);
    }
  }

  async login(email: string, password: string): Promise<void> {
    const response = await this.postJson('/api/auth/login', { email, password });
    if (response.status === 401) {
      throw new ApiError('Email or password is incorrect.', 401);
    }
    if (!response.ok) {
      throw await readApiError(response);
    }
    this.setTokens(this.toTokens(await response.json()));
  }

  logout(): void {
    this.setTokens(null);
  }

  /** fetch with the User's access token, refreshed first when it is about to expire and once more if refused. */
  async fetch(input: string, init: RequestInit = {}): Promise<Response> {
    if (this.tokens && this.tokens.expiresAt - expiryMargin <= this.options.now()) {
      await this.refresh();
    }

    const sentWith = this.tokens;
    const response = await this.send(input, init);
    if (response.status !== 401 || sentWith === null) {
      return response;
    }

    // Another request may have refreshed while this one was in flight; only refresh if it hasn't.
    const refreshed = this.tokens === sentWith ? await this.refresh() : this.tokens !== null;
    return refreshed ? this.send(input, init) : response;
  }

  private send(input: string, init: RequestInit): Promise<Response> {
    const headers = new Headers(init.headers);
    if (this.tokens) {
      headers.set('Authorization', `Bearer ${this.tokens.accessToken}`);
    }
    return this.options.fetch(input, { ...init, headers });
  }

  /** Exchanges the refresh token for new tokens; concurrent callers share one exchange. */
  private refresh(): Promise<boolean> {
    this.refreshing ??= this.exchangeRefreshToken().finally(() => {
      this.refreshing = null;
    });
    return this.refreshing;
  }

  private async exchangeRefreshToken(): Promise<boolean> {
    const refreshToken = this.tokens?.refreshToken;
    if (!refreshToken) {
      return false;
    }

    const response = await this.postJson('/api/auth/refresh', { refreshToken });
    if (!response.ok) {
      this.setTokens(null);
      return false;
    }

    this.setTokens(this.toTokens(await response.json()));
    return true;
  }

  private postJson(url: string, body: unknown): Promise<Response> {
    return this.options.fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
  }

  private toTokens(response: AccessTokenResponse): Tokens {
    return {
      accessToken: response.accessToken,
      refreshToken: response.refreshToken,
      expiresAt: this.options.now() + response.expiresIn * 1000,
    };
  }

  private setTokens(tokens: Tokens | null): void {
    const wasLoggedIn = this.tokens !== null;
    this.tokens = tokens;
    if (tokens) {
      this.options.store.setItem(storageKey, JSON.stringify(tokens));
    } else {
      this.options.store.removeItem(storageKey);
    }
    if (wasLoggedIn !== (tokens !== null)) {
      this.listeners.forEach((listener) => listener());
    }
  }
}

function load(store: KeyValueStore): Tokens | null {
  const stored = store.getItem(storageKey);
  if (!stored) {
    return null;
  }
  try {
    return JSON.parse(stored) as Tokens;
  } catch {
    return null;
  }
}
