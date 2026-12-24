import type { Operation } from '../processing/operations';
import { formatBytes, formatTime } from '../common/format';
import { formatDuration } from '../videos/format';
import type { JobParameters, Output } from './api';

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


export function formatDateTime(iso: string): string {
  return new Date(iso).toLocaleString();
}
