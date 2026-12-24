import { send, type AuthorizedFetch } from '../api/send';

export type { AuthorizedFetch };

export type VideoStatus = 'AwaitingUpload' | 'Ready' | 'Rejected';

export type VideoRejectionReason = 'NotAVideo' | 'ContainerNotAllowed' | 'TooLarge';

export interface MediaMetadata {
  container: string;
  durationSeconds: number | null;
  width: number | null;
  height: number | null;
  videoCodec: string | null;
  audioCodec: string | null;
  bitrate: number | null;
  frameRate: number | null;
  hasAudio: boolean;
}

export interface Video {
  id: string;
  fileName: string;
  status: VideoStatus;
  rejectionReason: VideoRejectionReason | null;
  declaredSize: number;
  size: number | null;
  metadata: MediaMetadata | null;
  createdAt: string;
  confirmedAt: string | null;
}

export interface VideoPage {
  items: Video[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface UploadSlot {
  videoId: string;
  uploadUrl: string;
  expiresAt: string;
}

export interface DownloadLink {
  url: string;
  expiresAt: string;
}

export function createUploadSlot(fetch: AuthorizedFetch, fileName: string, size: number): Promise<UploadSlot> {
  return send(fetch, '/api/videos', { method: 'POST', body: { fileName, size } });
}

export function confirm(fetch: AuthorizedFetch, videoId: string): Promise<Video> {
  return send(fetch, `/api/videos/${videoId}/confirm`, { method: 'POST' });
}

export function listVideos(fetch: AuthorizedFetch, page: number, pageSize: number): Promise<VideoPage> {
  return send(fetch, `/api/videos?page=${page}&pageSize=${pageSize}`);
}

export function getVideoDownload(fetch: AuthorizedFetch, videoId: string): Promise<DownloadLink> {
  return send(fetch, `/api/videos/${videoId}/download`);
}

export function getVideo(fetch: AuthorizedFetch, videoId: string): Promise<Video> {
  return send(fetch, `/api/videos/${videoId}`);
}
