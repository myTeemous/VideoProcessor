import { readApiError } from './errors';

/** fetch with the User's access token: AuthSession.fetch. */
export type AuthorizedFetch = (input: string, init?: RequestInit) => Promise<Response>;

/** Calls the Api and reads its JSON response, throwing an ApiError for an error response. */
export async function send<T>(
  fetch: AuthorizedFetch,
  url: string,
  options: { method?: string; body?: unknown } = {},
): Promise<T> {
  const init: RequestInit = {};
  if (options.method) {
    init.method = options.method;
  }
  if (options.body !== undefined) {
    init.headers = { 'Content-Type': 'application/json' };
    init.body = JSON.stringify(options.body);
  }

  const response = await fetch(url, init);
  if (!response.ok) {
    throw await readApiError(response);
  }
  return (await response.json()) as T;
}
