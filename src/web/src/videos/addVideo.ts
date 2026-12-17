import { confirm, createUploadSlot, type AuthorizedFetch, type Video } from './api';

/** Uploads a file to an Upload slot URL, reporting the bytes sent so far. */
export type BlockUploader = (
  url: string,
  file: File,
  onProgress: (loadedBytes: number) => void,
  signal?: AbortSignal,
) => Promise<void>;

export interface AddVideoDependencies {
  fetch: AuthorizedFetch;
  uploadBlocks: BlockUploader;
}

/**
 * Adds a Video the way ADR-0001 describes: creates an Upload slot, uploads the file straight to Blob Storage
 * through the slot's URL, then Confirms. Resolves with the confirmed Video, which is Ready or Rejected.
 */
export async function addVideo(
  { fetch, uploadBlocks }: AddVideoDependencies,
  file: File,
  onProgress: (fraction: number) => void,
  signal?: AbortSignal,
): Promise<Video> {
  const slot = await createUploadSlot(fetch, file.name, file.size);

  onProgress(0);
  await uploadBlocks(slot.uploadUrl, file, (loaded) => onProgress(file.size === 0 ? 1 : loaded / file.size), signal);

  return confirm(fetch, slot.videoId);
}
