import { describe, expect, it } from 'vitest';
import type { MediaMetadata } from '../api/contracts';
import type { Video } from '../videos/api';
import { buildRequest, offeredOperations, parseTimestamp, resizeHeightsFor } from './operations';

function readyVideo(metadata: Partial<MediaMetadata> = {}): Video {
  return {
    id: '0b0f6c1e-4a0e-4c8f-9a43-2f0e0a1b2c3d',
    fileName: 'holiday.mp4',
    status: 'Ready',
    rejectionReason: null,
    declaredSize: 2048,
    size: 2048,
    metadata: {
      container: 'mp4',
      durationSeconds: 60,
      width: 1920,
      height: 1080,
      videoCodec: 'h264',
      audioCodec: 'aac',
      bitrate: 5_000_000,
      frameRate: 30,
      hasAudio: true,
      ...metadata,
    },
    createdAt: '2026-12-17T10:00:00Z',
    confirmedAt: '2026-12-17T10:01:00Z',
  };
}

describe('offeredOperations', () => {
  it('offers all six Operations for a 1080p MP4 with audio', () => {
    const offered = offeredOperations(readyVideo());

    expect(offered.map((o) => [o.operation, o.unavailableReason])).toEqual([
      ['ThumbnailExtraction', null],
      ['Trim', null],
      ['Convert', null],
      ['Resize', null],
      ['AudioExtraction', null],
      ['Compress', null],
    ]);
  });

  it('makes Audio extraction unavailable for a Video without audio', () => {
    const audio = offeredOperations(readyVideo({ hasAudio: false, audioCodec: null })).find(
      (o) => o.operation === 'AudioExtraction',
    );

    expect(audio?.unavailableReason).toBe('This Video has no audio.');
  });

  it('makes Trim and Resize unavailable for a container they cannot write', () => {
    const offered = offeredOperations(readyVideo({ container: 'flv' }));

    expect(offered.filter((o) => o.unavailableReason).map((o) => o.operation)).toEqual(['Trim', 'Resize']);
  });

  it('makes Resize unavailable when the Video is shorter than the smallest height', () => {
    const resize = offeredOperations(readyVideo({ width: 426, height: 240 })).find((o) => o.operation === 'Resize');

    expect(resize?.unavailableReason).toBe('This Video is less than 360 pixels high.');
  });

  it('makes Resize unavailable when the Video has no known height', () => {
    const resize = offeredOperations(readyVideo({ width: null, height: null })).find((o) => o.operation === 'Resize');

    expect(resize?.unavailableReason).toBe("This Video's size isn't known.");
  });
});

describe('resizeHeightsFor', () => {
  it('offers only the heights at or below the Video’s own', () => {
    expect(resizeHeightsFor(readyVideo({ width: 1280, height: 720 }))).toEqual([720, 480, 360]);
    expect(resizeHeightsFor(readyVideo({ width: 1000, height: 1000 }))).toEqual([720, 480, 360]);
    expect(resizeHeightsFor(readyVideo({ width: 3840, height: 2160 }))).toEqual([2160, 1440, 1080, 720, 480, 360]);
  });
});

describe('buildRequest', () => {
  it('reads a Thumbnail timestamp given as minutes and seconds', () => {
    expect(buildRequest(readyVideo(), 'ThumbnailExtraction', { timestampSeconds: '0:45.5' })).toEqual({
      ok: true,
      body: { timestampSeconds: 45.5 },
    });
  });

  it('refuses a Thumbnail timestamp that is unreadable or not before the end of the Video', () => {
    expect(buildRequest(readyVideo(), 'ThumbnailExtraction', { timestampSeconds: 'soon' })).toEqual({
      ok: false,
      fieldErrors: { timestampSeconds: ['Enter a time such as 75, 75.5 or 1:15.5.'] },
    });
    expect(buildRequest(readyVideo(), 'ThumbnailExtraction', { timestampSeconds: '1:00' })).toEqual({
      ok: false,
      fieldErrors: { timestampSeconds: ['Must be before the end of the Video, at 1:00.'] },
    });
  });

  it('names the end of the Video exactly, not rounded to a whole second', () => {
    expect(
      buildRequest(readyVideo({ durationSeconds: 59.6 }), 'ThumbnailExtraction', { timestampSeconds: '59.8' }),
    ).toEqual({
      ok: false,
      fieldErrors: { timestampSeconds: ['Must be before the end of the Video, at 0:59.6.'] },
    });
  });

  it('names an end of the Video that a Trim can actually end at', () => {
    const video = readyVideo({ durationSeconds: 4.0336 });

    expect(buildRequest(video, 'Trim', { startSeconds: '0', endSeconds: '0:04.034' })).toEqual({
      ok: false,
      fieldErrors: { endSeconds: ['Must be no later than the end of the Video, at 0:04.033.'] },
    });
    expect(buildRequest(video, 'Trim', { startSeconds: '0', endSeconds: '0:04.033' })).toEqual({
      ok: true,
      body: { startSeconds: 0, endSeconds: 4.033 },
    });
  });

  it('takes any Thumbnail timestamp when the Video’s duration isn’t known', () => {
    expect(
      buildRequest(readyVideo({ durationSeconds: null }), 'ThumbnailExtraction', { timestampSeconds: '5:00' }),
    ).toEqual({ ok: true, body: { timestampSeconds: 300 } });
  });

  it('builds a Trim from a start and an end up to the end of the Video', () => {
    expect(buildRequest(readyVideo(), 'Trim', { startSeconds: '10', endSeconds: '1:00' })).toEqual({
      ok: true,
      body: { startSeconds: 10, endSeconds: 60 },
    });
  });

  it('refuses a Trim that ends before it starts or after the Video ends, against each field', () => {
    expect(buildRequest(readyVideo(), 'Trim', { startSeconds: '', endSeconds: '1:01' })).toEqual({
      ok: false,
      fieldErrors: {
        startSeconds: ['Enter a time such as 75, 75.5 or 1:15.5.'],
        endSeconds: ['Must be no later than the end of the Video, at 1:00.'],
      },
    });
    expect(buildRequest(readyVideo(), 'Trim', { startSeconds: '20', endSeconds: '20' })).toEqual({
      ok: false,
      fieldErrors: { endSeconds: ['Must be after the start.'] },
    });
  });

  it('builds a Convert to MP4 or WebM only', () => {
    expect(buildRequest(readyVideo(), 'Convert', { container: 'webm' })).toEqual({
      ok: true,
      body: { container: 'webm' },
    });
    expect(buildRequest(readyVideo(), 'Convert', { container: 'mkv' })).toEqual({
      ok: false,
      fieldErrors: { container: ['Choose MP4 or WebM.'] },
    });
  });

  it('builds a Resize only to a height at or below the Video’s own', () => {
    const video = readyVideo({ width: 1280, height: 720 });

    expect(buildRequest(video, 'Resize', { height: '480' })).toEqual({ ok: true, body: { height: 480 } });
    expect(buildRequest(video, 'Resize', { height: '1080' })).toEqual({
      ok: false,
      fieldErrors: { height: ['Choose one of: 720, 480, 360.'] },
    });
  });

  it('builds a Compress from a whole CRF of 18 to 35 and a known preset', () => {
    expect(buildRequest(readyVideo(), 'Compress', { crf: '23', preset: 'slow' })).toEqual({
      ok: true,
      body: { crf: 23, preset: 'slow' },
    });
    expect(buildRequest(readyVideo(), 'Compress', { crf: '17.5', preset: 'warp' })).toEqual({
      ok: false,
      fieldErrors: {
        crf: ['Choose a whole number from 18 to 35.'],
        preset: ['Choose one of the presets.'],
      },
    });
  });

  it('builds an Audio extraction with no body', () => {
    expect(buildRequest(readyVideo(), 'AudioExtraction', {})).toEqual({ ok: true, body: null });
  });
});

describe('parseTimestamp', () => {
  it('reads seconds, m:ss and h:mm:ss', () => {
    expect(parseTimestamp('75.5')).toBe(75.5);
    expect(parseTimestamp(' 1:15.5 ')).toBe(75.5);
    expect(parseTimestamp('1:02:05')).toBe(3725);
  });

  it('refuses minutes or seconds of 60 or more after the first part, and anything that isn’t a time', () => {
    expect(parseTimestamp('1:75')).toBeNull();
    expect(parseTimestamp('1:60:00')).toBeNull();
    expect(parseTimestamp('')).toBeNull();
    expect(parseTimestamp('-5')).toBeNull();
    expect(parseTimestamp('1::5')).toBeNull();
  });
});
