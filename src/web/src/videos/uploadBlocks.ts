import { BlockBlobClient } from '@azure/storage-blob';
import type { BlockUploader } from './addVideo';

const blockSize = 8 * 1024 * 1024;

/**
 * Uploads in 8 MiB blocks, four at a time, through an Upload slot's write-only SAS URL. Files up to one block go in
 * a single request.
 */
export const uploadBlocks: BlockUploader = async (url, file, onProgress, signal) => {
  await new BlockBlobClient(url).uploadData(file, {
    blockSize,
    maxSingleShotSize: blockSize,
    concurrency: 4,
    abortSignal: signal,
    blobHTTPHeaders: file.type ? { blobContentType: file.type } : undefined,
    onProgress: (progress) => onProgress(progress.loadedBytes),
  });
};
