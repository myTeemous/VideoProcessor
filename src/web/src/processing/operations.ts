import type { FieldErrors } from '../api/errors';
import type { Video } from '../videos/api';
import { formatTime } from '../common/format';

export type Operation = 'ThumbnailExtraction' | 'Trim' | 'Convert' | 'Resize' | 'AudioExtraction' | 'Compress';

/** An Operation as a Video's processing form offers it: available, or why not. */
export interface OfferedOperation {
  operation: Operation;
  unavailableReason: string | null;
}

/** The heights, in pixels, Resize accepts: the Api's ResizeHeights. */
export const resizeHeights = [2160, 1440, 1080, 720, 480, 360] as const;

/** The containers Convert writes: the Api's ConvertTargets. */
export const convertContainers = [
  { value: 'mp4', label: 'MP4 (H.264, AAC)' },
  { value: 'webm', label: 'WebM (VP9, Opus)' },
] as const;

/** The CRFs Compress accepts: the Api's CompressSettings. Lower keeps more quality in a larger file. */
export const crfRange = { min: 18, max: 35, default: 23 } as const;

/** The x264 presets Compress accepts, fastest first: the Api's EncodingPreset. */
export const compressPresets = [
  'ultrafast',
  'superfast',
  'veryfast',
  'faster',
  'fast',
  'medium',
  'slow',
  'slower',
  'veryslow',
] as const;

// The containers Trim and Resize write, as FFprobe names them; they keep the Video's own (the Api's Container).
const writableContainers = ['mp4', 'mov', 'webm', 'mkv', 'avi'];

/** The six Operations, in the order the forms show them, each with whether this Video can take it. */
export function offeredOperations(video: Video): OfferedOperation[] {
  const metadata = video.metadata;
  const writable = metadata != null && writableContainers.includes(metadata.container.toLowerCase());
  const notWritable = writable ? null : "This Video's container can't be written back.";

  return [
    { operation: 'ThumbnailExtraction', unavailableReason: null },
    { operation: 'Trim', unavailableReason: notWritable },
    { operation: 'Convert', unavailableReason: null },
    { operation: 'Resize', unavailableReason: notWritable ?? resizeUnavailableReason(video) },
    { operation: 'AudioExtraction', unavailableReason: metadata?.hasAudio ? null : 'This Video has no audio.' },
    { operation: 'Compress', unavailableReason: null },
  ];
}

/** The heights a Resize of this Video can take: those at or below its own, since Resize doesn't upscale. */
export function resizeHeightsFor(video: Video): number[] {
  const height = video.metadata?.height;
  return height ? resizeHeights.filter((h) => h <= height) : [];
}

function resizeUnavailableReason(video: Video): string | null {
  if (!video.metadata?.width || !video.metadata.height) {
    return "This Video's size isn't known.";
  }
  if (resizeHeightsFor(video).length === 0) {
    return `This Video is less than ${Math.min(...resizeHeights)} pixels high.`;
  }
  return null;
}

/** A form's values, by the Api's request field names; text, as inputs give them. */
export type FormValues = Record<string, string>;

/** The request body for an Operation, or the problems with the form's values, by field. */
export type BuiltRequest = { ok: true; body: Record<string, unknown> | null } | { ok: false; fieldErrors: FieldErrors };

/** Checks a form's values against what the Api will accept for this Video, and builds the request body. */
export function buildRequest(video: Video, operation: Operation, values: FormValues): BuiltRequest {
  const errors: FieldErrors = {};
  const fail = (field: string, message: string) => {
    errors[field] = [message];
  };
  const duration = video.metadata?.durationSeconds ?? null;
  const end = duration == null ? '' : `the end of the Video, at ${formatTime(duration)}`;

  /** The field read as a time, or null after recording why it can't be. */
  const time = (field: string): number | null => {
    const seconds = parseTimestamp(values[field] ?? '');
    if (seconds == null) {
      fail(field, 'Enter a time such as 75, 75.5 or 1:15.5.');
    }
    return seconds;
  };

  let body: Record<string, unknown> | null;
  switch (operation) {
    case 'ThumbnailExtraction': {
      const timestampSeconds = time('timestampSeconds');
      if (timestampSeconds != null && duration != null && timestampSeconds >= duration) {
        fail('timestampSeconds', `Must be before ${end}.`);
      }
      body = { timestampSeconds };
      break;
    }
    case 'Trim': {
      const startSeconds = time('startSeconds');
      const endSeconds = time('endSeconds');
      if (endSeconds != null && duration != null && endSeconds > duration) {
        fail('endSeconds', `Must be no later than ${end}.`);
      } else if (startSeconds != null && endSeconds != null && endSeconds <= startSeconds) {
        fail('endSeconds', 'Must be after the start.');
      }
      body = { startSeconds, endSeconds };
      break;
    }
    case 'Convert': {
      const container = values.container ?? '';
      if (!convertContainers.some((c) => c.value === container)) {
        fail('container', 'Choose MP4 or WebM.');
      }
      body = { container };
      break;
    }
    case 'Resize': {
      const allowed = resizeHeightsFor(video);
      const height = Number(values.height);
      if (!allowed.includes(height)) {
        fail('height', `Choose one of: ${allowed.join(', ')}.`);
      }
      body = { height };
      break;
    }
    case 'Compress': {
      const crf = Number(values.crf);
      if (!/^\d+$/.test(values.crf?.trim() ?? '') || crf < crfRange.min || crf > crfRange.max) {
        fail('crf', `Choose a whole number from ${crfRange.min} to ${crfRange.max}.`);
      }
      const preset = values.preset ?? '';
      if (!(compressPresets as readonly string[]).includes(preset)) {
        fail('preset', 'Choose one of the presets.');
      }
      body = { crf, preset };
      break;
    }
    case 'AudioExtraction':
      body = null;
      break;
  }

  return Object.keys(errors).length > 0 ? { ok: false, fieldErrors: errors } : { ok: true, body };
}

/** "75.5", "1:15.5" or "0:01:15.5" → 75.5 seconds; null for anything else. */
export function parseTimestamp(text: string): number | null {
  const parts = text.trim().split(':');
  if (parts.length > 3 || parts.some((p) => !/^\d+(\.\d+)?$/.test(p))) {
    return null;
  }
  // Only the first part may run past 59: "1:75" is a typo, not 2:15.
  if (parts.slice(1).some((p) => Number(p) >= 60)) {
    return null;
  }
  return parts.reduce((total, part) => total * 60 + Number(part), 0);
}
