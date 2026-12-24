import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router';
import { useAuth } from '../auth/AuthContext';
import { AppHeader } from '../common/AppHeader';
import { DownloadButton } from '../common/DownloadButton';
import { formatBytes } from '../common/format';
import { JobList } from '../jobs/JobList';
import { ProcessingPanel } from '../processing/ProcessingPanel';
import { getVideo, getVideoDownload, type Video } from './api';
import { formatDuration, formatResolution, rejectionText, statusLabel } from './format';

/** One Video: its metadata, the forms that start its Operations, and its Jobs. */
export function VideoPage() {
  const { id = '' } = useParams();
  const { session } = useAuth();
  const [video, setVideo] = useState<Video | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [jobsReloadKey, setJobsReloadKey] = useState(0);

  useEffect(() => {
    let current = true;
    setVideo(null);
    setError(null);
    getVideo(session.fetch, id).then(
      (v) => current && setVideo(v),
      (e: unknown) => current && setError(e instanceof Error ? e.message : 'Loading the Video failed.'),
    );
    return () => {
      current = false;
    };
  }, [session, id]);

  return (
    <>
      <AppHeader />
      <main>
        <p>
          <Link to="/">← Your Videos</Link>
        </p>
        {error && (
          <p className="error" role="alert">
            {error}
          </p>
        )}
        {!error && !video && <p>Loading the Video…</p>}
        {video && (
          <>
            <VideoDetails video={video} />
            {video.status === 'Ready' ? (
              <ProcessingPanel video={video} onSubmitted={() => setJobsReloadKey((k) => k + 1)} />
            ) : (
              <p>Only a Ready Video can be processed.</p>
            )}
            <h2>Jobs for this Video</h2>
            <p>
              <Link to={`/jobs?videoId=${video.id}`}>Filter all Jobs by this Video</Link>
            </p>
            <JobList key={video.id} videoId={video.id} reloadKey={jobsReloadKey} />
          </>
        )}
      </main>
    </>
  );
}

function VideoDetails({ video }: { video: Video }) {
  const { session } = useAuth();
  const metadata = video.metadata;
  return (
    <section className="panel">
      <h2>{video.fileName}</h2>
      <dl className="details">
        <dt>Status</dt>
        <dd>
          <span className={`status status-${video.status}`}>{statusLabel(video.status)}</span>
          {video.status === 'Rejected' && <div className="reason">{rejectionText(video.rejectionReason)}</div>}
        </dd>
        {metadata && (
          <>
            <dt>Container</dt>
            <dd>{metadata.container.toUpperCase()}</dd>
            <dt>Duration</dt>
            <dd>{formatDuration(metadata.durationSeconds)}</dd>
            <dt>Resolution</dt>
            <dd>{formatResolution(video)}</dd>
            <dt>Codecs</dt>
            <dd>{[metadata.videoCodec, metadata.audioCodec ?? 'no audio'].filter(Boolean).join(', ')}</dd>
            {metadata.frameRate != null && (
              <>
                <dt>Frame rate</dt>
                <dd>{Math.round(metadata.frameRate * 100) / 100} fps</dd>
              </>
            )}
            {metadata.bitrate != null && (
              <>
                <dt>Bitrate</dt>
                <dd>{Math.round(metadata.bitrate / 1000)} kbps</dd>
              </>
            )}
          </>
        )}
        {video.size != null && (
          <>
            <dt>Size</dt>
            <dd>{formatBytes(video.size)}</dd>
          </>
        )}
      </dl>
      {video.status === 'Ready' && <DownloadButton getLink={() => getVideoDownload(session.fetch, video.id)} />}
    </section>
  );
}
