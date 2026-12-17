import { readApiError } from '../api/errors';

/** fetch with the User's access token: AuthSession.fetch. */
export type AuthorizedFetch = (input: string, init?: RequestInit) => Promise<Response>;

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

async function send<T>(fetch: AuthorizedFetch, url: string, options: { method?: string; body?: unknown } = {}): Promise<T> {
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
