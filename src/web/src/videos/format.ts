import type { Video, VideoRejectionReason, VideoStatus } from './api';

const statusLabels: Record<VideoStatus, string> = {
  AwaitingUpload: 'Awaiting upload',
  Ready: 'Ready',
  Rejected: 'Rejected',
};

const rejectionReasons: Record<VideoRejectionReason, string> = {
  NotAVideo: "The file isn't a video that can be read.",
  ContainerNotAllowed: "The video's container isn't supported.",
  TooLarge: 'The file is larger than the maximum size.',
};

export function statusLabel(status: VideoStatus): string {
  return statusLabels[status];
}

export function rejectionText(reason: VideoRejectionReason | null): string {
  return reason ? rejectionReasons[reason] : 'The file was not accepted.';
}

/** 75.4 → "1:15"; 3725 → "1:02:05". */
export function formatDuration(seconds: number | null | undefined): string {
  if (seconds == null) {
    return '—';
  }
  const total = Math.round(seconds);
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = String(total % 60).padStart(2, '0');
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${s}` : `${m}:${s}`;
}

export function formatResolution(video: Video): string {
  const { width, height } = video.metadata ?? {};
  return width && height ? `${width}×${height}` : '—';
}
