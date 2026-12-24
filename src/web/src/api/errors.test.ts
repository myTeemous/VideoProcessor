import { describe, expect, it } from 'vitest';
import { readApiError } from './errors';

function problem(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } });
}

describe('readApiError', () => {
  it('keeps each validation message under the field the Api named', async () => {
    const error = await readApiError(
      problem(400, {
        title: 'One or more validation errors occurred.',
        errors: {
          startSeconds: ["'Start Seconds' must be greater than or equal to '0'."],
          endSeconds: ["'End Seconds' must be greater than '4'.", "'End Seconds' must be less than '2147483647'."],
        },
      }),
    );

    expect(error.status).toBe(400);
    expect(error.fieldErrors).toEqual({
      startSeconds: ["'Start Seconds' must be greater than or equal to '0'."],
      endSeconds: ["'End Seconds' must be greater than '4'.", "'End Seconds' must be less than '2147483647'."],
    });
  });

  it('has no field errors for a problem without them', async () => {
    const error = await readApiError(problem(409, { title: 'Conflict', detail: 'Video 1 is Rejected, not Ready.' }));

    expect(error.message).toBe('Video 1 is Rejected, not Ready.');
    expect(error.fieldErrors).toEqual({});
  });

  it('has no field errors for a response that is not JSON', async () => {
    const error = await readApiError(new Response('Bad gateway', { status: 502 }));

    expect(error.message).toBe('The request failed (502).');
    expect(error.fieldErrors).toEqual({});
  });
});
