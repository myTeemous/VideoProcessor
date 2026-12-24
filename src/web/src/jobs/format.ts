import type { Operation } from '../processing/operations';
import { formatDuration } from '../videos/format';
import type { Job, JobParameters, Output } from './api';

const operationLabels: Record<Operation, string> = {
  ThumbnailExtraction: 'Thumbnail extraction',
  Trim: 'Trim',
  Convert: 'Convert',
  Resize: 'Resize',
  AudioExtraction: 'Audio extraction',
  Compress: 'Compress',
};

export function operationLabel(operation: Operation): string {
  return operationLabels[operation];
}

/** What the Job was asked to do, e.g. "at 1:15" or "to 1280×720". */
export function describeParameters(parameters: JobParameters): string {
  switch (parameters.operation) {
    case 'ThumbnailExtraction':
      return `at ${formatTime(parameters.timestampSeconds)}`;
    case 'Trim':
      return `${formatTime(parameters.startSeconds)} to ${formatTime(parameters.endSeconds)}`;
    case 'Convert':
      return `to ${parameters.container.toUpperCase()}`;
    case 'Resize':
      return `to ${parameters.width}×${parameters.height}`;
    case 'AudioExtraction':
      return 'as MP3';
    case 'Compress':
      return `CRF ${parameters.crf}, ${parameters.preset}`;
  }
}

/** The Output's kind, size and shape, e.g. "Video · MP4 · 1280×720 · 0:42 · 3.1 MB". */
export function describeOutput(output: Output): string {
  const { container, width, height, durationSeconds } = output.metadata;
  const parts: string[] = [output.mediaType, container.toUpperCase()];
  if (width && height) {
    parts.push(`${width}×${height}`);
  }
  if (output.mediaType !== 'Image' && durationSeconds != null) {
    parts.push(formatDuration(durationSeconds));
  }
  parts.push(formatBytes(output.size));
  return parts.join(' · ');
}

export function formatBytes(bytes: number): string {
  const units = ['bytes', 'KB', 'MB', 'GB', 'TB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return unit === 0 ? `${value} ${units[0]}` : `${value.toFixed(1)} ${units[unit]}`;
}

export function formatCreatedAt(job: Job): string {
  return new Date(job.createdAt).toLocaleString();
}

/** Seconds as m:ss, keeping tenths when there are any: 75.5 → "1:15.5". */
function formatTime(seconds: number): string {
  const whole = Math.floor(seconds);
  const tenths = Math.round((seconds - whole) * 10);
  return tenths > 0 && tenths < 10 ? `${formatDuration(whole)}.${tenths}` : formatDuration(seconds);
}
