import { describe, expect, it } from 'vitest';
import { addVideo, type BlockUploader } from './addVideo';
import type { Video } from './api';

const uploadUrl = 'http://localhost:10000/devstoreaccount1/uploads/abc?sig=x';
const videoId = '0b0f6c1e-4a0e-4c8f-9a43-2f0e0a1b2c3d';

function confirmedVideo(overrides: Partial<Video>): Video {
  return {
    id: videoId,
    fileName: 'holiday.mp4',
    status: 'Ready',
    rejectionReason: null,
    declaredSize: 2048,
    size: 2048,
    metadata: null,
    createdAt: '2026-12-17T10:00:00Z',
    confirmedAt: '2026-12-17T10:01:00Z',
    ...overrides,
  };
}

/** A fake Api for the two calls of adding a Video, recording the calls and the blob upload in one log. */
function setUp(confirm: Response, slot?: Response) {
  const log: string[] = [];
  const fetch = async (input: string, init: RequestInit = {}) => {
    log.push(`${init.method ?? 'GET'} ${input} ${init.body ?? ''}`.trim());
    if (input === '/api/videos') {
      return slot ?? json(201, { videoId, uploadUrl, expiresAt: '2026-12-17T11:00:00Z' });
    }
    return confirm;
  };
  const uploadBlocks: BlockUploader = async (url, file, onProgress) => {
    log.push(`upload ${file.size} bytes to ${url}`);
    onProgress(1024);
    onProgress(2048);
  };
  return { log, fetch, uploadBlocks };
}

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

const file = new File([new Uint8Array(2048)], 'holiday.mp4', { type: 'video/mp4' });

describe('addVideo', () => {
  it('creates an Upload slot, uploads the file to its URL, then confirms the Video', async () => {
    const { log, fetch, uploadBlocks } = setUp(json(200, confirmedVideo({})));

    const video = await addVideo({ fetch, uploadBlocks }, file, () => {});

    expect(log).toEqual([
      'POST /api/videos {"fileName":"holiday.mp4","size":2048}',
      `upload 2048 bytes to ${uploadUrl}`,
      `POST /api/videos/${videoId}/confirm`,
    ]);
    expect(video.status).toBe('Ready');
  });

  it('reports progress as the fraction of the file uploaded', async () => {
    const { fetch, uploadBlocks } = setUp(json(200, confirmedVideo({})));
    const progress: number[] = [];

    await addVideo({ fetch, uploadBlocks }, file, (fraction) => progress.push(fraction));

    expect(progress).toEqual([0, 0.5, 1]);
  });

  it('returns a Rejected Video with its reason rather than failing', async () => {
    const { fetch, uploadBlocks } = setUp(
      json(200, confirmedVideo({ status: 'Rejected', rejectionReason: 'NotAVideo', size: 2048 })),
    );

    const video = await addVideo({ fetch, uploadBlocks }, file, () => {});

    expect(video.status).toBe('Rejected');
    expect(video.rejectionReason).toBe('NotAVideo');
  });

  it("fails with the Api's reason when the Upload slot is refused, without uploading", async () => {
    const { log, fetch, uploadBlocks } = setUp(
      json(200, confirmedVideo({})),
      json(400, { title: 'One or more validation errors occurred.', errors: { size: ["'Size' must not exceed the maximum upload size of 5368709120 bytes."] } }),
    );

    await expect(addVideo({ fetch, uploadBlocks }, file, () => {})).rejects.toThrow(
      "'Size' must not exceed the maximum upload size of 5368709120 bytes.",
    );
    expect(log).toHaveLength(1);
  });

  it("fails with the Api's reason when Confirm is refused", async () => {
    const { fetch, uploadBlocks } = setUp(
      json(400, { title: 'Bad Request', status: 400, detail: 'No file has been uploaded for this Video.', code: 'video.blob_missing' }),
    );

    await expect(addVideo({ fetch, uploadBlocks }, file, () => {})).rejects.toThrow('No file has been uploaded for this Video.');
  });
});
