/** Media metadata as the Api shows it, for Videos and Outputs alike. */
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

/** A short-lived, read-only URL for a Video or an Output. */
export interface DownloadLink {
  url: string;
  expiresAt: string;
}
