import { describe, expect, it } from 'vitest';
import { ApiError } from '../api/errors';
import { listJobs, needsPolling, submitOperation, type Job, type JobStatus } from './api';

const videoId = '0b0f6c1e-4a0e-4c8f-9a43-2f0e0a1b2c3d';

function job(status: JobStatus): Job {
  return {
    id: `job-${status}`,
    videoId,
    operation: 'AudioExtraction',
    parameters: { operation: 'AudioExtraction' },
    status,
    errorMessage: null,
    createdAt: '2026-12-17T10:00:00Z',
    startedAt: null,
    completedAt: null,
    output: null,
  };
}

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

/** A fake Api that answers every call with one response, recording each call. */
function fakeApi(response: () => Response) {
  const calls: string[] = [];
  const fetch = async (input: string, init: RequestInit = {}) => {
    calls.push(`${init.method ?? 'GET'} ${input} ${init.body ?? ''}`.trim());
    return response();
  };
  return { calls, fetch };
}

describe('submitOperation', () => {
  it('posts each Operation to its own endpoint of the Video', async () => {
    const { calls, fetch } = fakeApi(() => json(202, job('Pending')));

    await submitOperation(fetch, videoId, 'ThumbnailExtraction', { timestampSeconds: 1.5 });
    await submitOperation(fetch, videoId, 'Trim', { startSeconds: 0, endSeconds: 2 });
    await submitOperation(fetch, videoId, 'Convert', { container: 'webm' });
    await submitOperation(fetch, videoId, 'Resize', { height: 360 });
    await submitOperation(fetch, videoId, 'AudioExtraction', null);
    await submitOperation(fetch, videoId, 'Compress', { crf: 28, preset: 'fast' });

    expect(calls).toEqual([
      `POST /api/videos/${videoId}/thumbnail {"timestampSeconds":1.5}`,
      `POST /api/videos/${videoId}/trim {"startSeconds":0,"endSeconds":2}`,
      `POST /api/videos/${videoId}/convert {"container":"webm"}`,
      `POST /api/videos/${videoId}/resize {"height":360}`,
      `POST /api/videos/${videoId}/audio`,
      `POST /api/videos/${videoId}/compress {"crf":28,"preset":"fast"}`,
    ]);
  });

  it('throws the Api’s validation errors by field', async () => {
    const { fetch } = fakeApi(() =>
      json(400, { errors: { endSeconds: ["'End Seconds' must be no later than the Video's duration of 4 seconds."] } }),
    );

    const error = await submitOperation(fetch, videoId, 'Trim', { startSeconds: 0, endSeconds: 9 }).catch((e) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).fieldErrors).toEqual({
      endSeconds: ["'End Seconds' must be no later than the Video's duration of 4 seconds."],
    });
  });
});

describe('listJobs', () => {
  it('asks for a page, with only the filters that are set', async () => {
    const { calls, fetch } = fakeApi(() => json(200, { items: [], page: 1, pageSize: 20, totalCount: 0 }));

    await listJobs(fetch, { page: 1, pageSize: 20 });
    await listJobs(fetch, { page: 2, pageSize: 20, videoId, status: 'Failed' });

    expect(calls).toEqual([
      'GET /api/jobs?page=1&pageSize=20',
      `GET /api/jobs?page=2&pageSize=20&videoId=${videoId}&status=Failed`,
    ]);
  });
});

describe('needsPolling', () => {
  it('polls while any shown Job is Pending or Processing', () => {
    expect(needsPolling([job('Completed'), job('Pending')])).toBe(true);
    expect(needsPolling([job('Failed'), job('Processing')])).toBe(true);
    expect(needsPolling([job('Completed'), job('Failed')])).toBe(false);
    expect(needsPolling([])).toBe(false);
  });
});
