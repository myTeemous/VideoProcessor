import { describe, expect, it } from 'vitest';
import { AuthSession, type KeyValueStore } from './session';

/** A fake Api: answers Identity's endpoints and one protected endpoint, and records what it was sent. */
function fakeApi() {
  let issued = 0;
  let validAccessToken: string | null = null;
  let validRefreshToken: string | null = null;
  const requests: { url: string; authorization: string | null; body: unknown }[] = [];
  const state = { refreshFails: false, refreshStatus: null as number | null };

  const issueTokens = () => {
    issued += 1;
    validAccessToken = `access-${issued}`;
    validRefreshToken = `refresh-${issued}`;
    return json(200, { tokenType: 'Bearer', accessToken: validAccessToken, expiresIn: 3600, refreshToken: validRefreshToken });
  };

  const fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = String(input);
    const authorization = new Headers(init?.headers).get('Authorization');
    const body = init?.body ? JSON.parse(String(init.body)) : undefined;
    requests.push({ url, authorization, body });

    switch (url) {
      case '/api/auth/register':
        return body.password.length < 6
          ? json(400, { title: 'One or more validation errors occurred.', errors: { PasswordTooShort: ['Passwords must be at least 6 characters.'] } })
          : new Response(null, { status: 200 });
      case '/api/auth/login':
        return body.password === 'Correct-horse-1' ? issueTokens() : json(401, { title: 'Unauthorized', status: 401, detail: 'Failed' });
      case '/api/auth/refresh':
        if (state.refreshStatus) {
          return new Response(null, { status: state.refreshStatus });
        }
        return !state.refreshFails && body.refreshToken === validRefreshToken ? issueTokens() : new Response(null, { status: 401 });
      default:
        return authorization === `Bearer ${validAccessToken}` ? json(200, { ok: true }) : new Response(null, { status: 401 });
    }
  };

  return {
    fetch,
    requests,
    state,
    /** The Api forgets the current access token, as it does once the token expires on its clock. */
    expireAccessToken: () => {
      validAccessToken = null;
    },
  };
}

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

function memoryStore(): KeyValueStore {
  const values = new Map<string, string>();
  return {
    getItem: (key) => values.get(key) ?? null,
    setItem: (key, value) => void values.set(key, value),
    removeItem: (key) => void values.delete(key),
  };
}

function setUp() {
  const api = fakeApi();
  const store = memoryStore();
  const clock = { now: Date.parse('2026-12-17T10:00:00Z') };
  const create = () => new AuthSession({ fetch: api.fetch, store, now: () => clock.now });
  return { api, store, clock, create, session: create() };
}

describe('AuthSession', () => {
  it('is logged out until the User logs in', async () => {
    const { session } = setUp();

    expect(session.isLoggedIn()).toBe(false);
    await session.login('user@example.com', 'Correct-horse-1');
    expect(session.isLoggedIn()).toBe(true);
  });

  it('sends the access token with authorized requests', async () => {
    const { api, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');

    const response = await session.fetch('/api/videos');

    expect(response.status).toBe(200);
    expect(api.requests.at(-1)?.authorization).toBe('Bearer access-1');
  });

  it('keeps the User logged in across page loads', async () => {
    const { create, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');

    const reloaded = create();

    expect(reloaded.isLoggedIn()).toBe(true);
    expect((await reloaded.fetch('/api/videos')).status).toBe(200);
  });

  it('refreshes an access token that is about to expire before sending the request', async () => {
    const { api, clock, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');

    clock.now += 3590 * 1000;
    api.expireAccessToken();
    const response = await session.fetch('/api/videos');

    expect(response.status).toBe(200);
    expect(api.requests.map((r) => r.url)).toEqual(['/api/auth/login', '/api/auth/refresh', '/api/videos']);
    expect(api.requests.at(-1)?.authorization).toBe('Bearer access-2');
  });

  it('refreshes and retries once when the Api rejects the access token', async () => {
    const { api, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');

    api.expireAccessToken();
    const response = await session.fetch('/api/videos');

    expect(response.status).toBe(200);
    expect(api.requests.map((r) => r.url)).toEqual(['/api/auth/login', '/api/videos', '/api/auth/refresh', '/api/videos']);
  });

  it('logs the User out, and tells listeners, when the refresh token is refused', async () => {
    const { api, create, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');
    let notified = 0;
    session.subscribe(() => (notified += 1));

    api.expireAccessToken();
    api.state.refreshFails = true;
    const response = await session.fetch('/api/videos');

    expect(response.status).toBe(401);
    expect(session.isLoggedIn()).toBe(false);
    expect(create().isLoggedIn()).toBe(false);
    expect(notified).toBeGreaterThan(0);
  });

  it('shares one refresh between concurrent requests', async () => {
    const { api, clock, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');

    clock.now += 3600 * 1000;
    api.expireAccessToken();
    const responses = await Promise.all([session.fetch('/api/videos'), session.fetch('/api/jobs')]);

    expect(responses.map((r) => r.status)).toEqual([200, 200]);
    expect(api.requests.filter((r) => r.url === '/api/auth/refresh')).toHaveLength(1);
  });

  it('says when the email or password is wrong', async () => {
    const { session } = setUp();

    await expect(session.login('user@example.com', 'wrong')).rejects.toThrow('Email or password is incorrect.');
    expect(session.isLoggedIn()).toBe(false);
  });

  it("shows Identity's reasons when registration is refused", async () => {
    const { session } = setUp();

    await expect(session.register('user@example.com', 'short')).rejects.toThrow('Passwords must be at least 6 characters.');
  });

  it('stays logged out when the User logs out while a refresh is in flight', async () => {
    const { api, clock, create, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');
    clock.now += 3600 * 1000;

    const request = session.fetch('/api/videos');
    expect(api.requests.at(-1)?.url).toBe('/api/auth/refresh');
    session.logout();
    await request;

    expect(session.isLoggedIn()).toBe(false);
    expect(create().isLoggedIn()).toBe(false);
  });

  it('keeps the User logged in when the Api fails to refresh for a reason other than the token', async () => {
    const { api, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');
    api.expireAccessToken();
    api.state.refreshStatus = 502;

    const response = await session.fetch('/api/videos');

    expect(response.status).toBe(401);
    expect(session.isLoggedIn()).toBe(true);
  });

  it('follows a logout in another tab', async () => {
    const { create, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');
    const otherTab = create();
    let notified = 0;
    session.subscribe(() => (notified += 1));

    otherTab.logout();
    session.syncFromStore();

    expect(session.isLoggedIn()).toBe(false);
    expect(notified).toBe(1);
  });

  it('does not log the browser back in by refreshing after another tab logged out', async () => {
    const { api, clock, create, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');
    const otherTab = create();

    otherTab.logout();
    clock.now += 3600 * 1000;
    api.expireAccessToken();
    await session.fetch('/api/videos');

    expect(session.isLoggedIn()).toBe(false);
    expect(create().isLoggedIn()).toBe(false);
  });

  it('logging out forgets the tokens', async () => {
    const { create, session } = setUp();
    await session.login('user@example.com', 'Correct-horse-1');

    session.logout();

    expect(session.isLoggedIn()).toBe(false);
    expect(create().isLoggedIn()).toBe(false);
  });
});
