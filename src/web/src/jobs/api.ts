import type { DownloadLink, MediaMetadata } from '../api/contracts';
import { send, type AuthorizedFetch } from '../api/send';
import type { compressPresets, convertContainers, Operation } from '../processing/operations';

export type JobStatus = 'Pending' | 'Processing' | 'Completed' | 'Failed';

export const jobStatuses: readonly JobStatus[] = ['Pending', 'Processing', 'Completed', 'Failed'];

/** An Operation's parameters as the Api shows them; operation says which shape it has. */
export type JobParameters =
  | { operation: 'ThumbnailExtraction'; timestampSeconds: number }
  | { operation: 'Trim'; startSeconds: number; endSeconds: number }
  | { operation: 'Convert'; container: (typeof convertContainers)[number]['value'] }
  | { operation: 'Resize'; width: number; height: number }
  | { operation: 'AudioExtraction' }
  | { operation: 'Compress'; crf: number; preset: (typeof compressPresets)[number] };

export type OutputMediaType = 'Video' | 'Image' | 'Audio';

/** The file a Completed Job produced. An image's metadata has only its container, width and height. */
export interface Output {
  mediaType: OutputMediaType;
  size: number;
  contentType: string;
  metadata: MediaMetadata;
}

export interface Job {
  id: string;
  videoId: string;
  operation: Operation;
  parameters: JobParameters;
  status: JobStatus;
  errorMessage: string | null;
  createdAt: string;
  startedAt: string | null;
  completedAt: string | null;
  output: Output | null;
}

export interface JobPage {
  items: Job[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface JobQuery {
  page: number;
  pageSize: number;
  videoId?: string;
  status?: JobStatus;
}

const operationPaths: Record<Operation, string> = {
  ThumbnailExtraction: 'thumbnail',
  Trim: 'trim',
  Convert: 'convert',
  Resize: 'resize',
  AudioExtraction: 'audio',
  Compress: 'compress',
};

/** Starts an Operation on a Ready Video; resolves with its Pending Job. A null body sends none (Audio extraction). */
export function submitOperation(
  fetch: AuthorizedFetch,
  videoId: string,
  operation: Operation,
  body: Record<string, unknown> | null,
): Promise<Job> {
  return send(fetch, `/api/videos/${videoId}/${operationPaths[operation]}`, {
    method: 'POST',
    body: body ?? undefined,
  });
}

export function listJobs(fetch: AuthorizedFetch, query: JobQuery): Promise<JobPage> {
  const params = new URLSearchParams({ page: String(query.page), pageSize: String(query.pageSize) });
  if (query.videoId) {
    params.set('videoId', query.videoId);
  }
  if (query.status) {
    params.set('status', query.status);
  }
  return send(fetch, `/api/jobs?${params}`);
}

export function getOutputDownload(fetch: AuthorizedFetch, jobId: string): Promise<DownloadLink> {
  return send(fetch, `/api/jobs/${jobId}/output/download`);
}

/** Whether any of these Jobs can still change status, so the list showing them should poll. */
export function needsPolling(jobs: readonly Job[]): boolean {
  return jobs.some((job) => job.status === 'Pending' || job.status === 'Processing');
}
