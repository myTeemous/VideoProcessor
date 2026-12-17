import { useEffect, useState } from 'react';
import { useAuth } from '../auth/AuthContext';
import { getVideoDownload, listVideos, type Video, type VideoPage } from './api';
import { formatDuration, formatResolution, rejectionText, statusLabel } from './format';

const pageSize = 20;

/** The User's Videos, newest first, a page at a time. Changing <paramref name="version"/> reloads the page. */
export function VideoList({ page, onPageChange, version }: { page: number; onPageChange: (page: number) => void; version: number }) {
  const { session } = useAuth();
  const [result, setResult] = useState<VideoPage | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let current = true;
    setError(null);
    listVideos((url, init) => session.fetch(url, init), page, pageSize).then(
      (videos) => current && setResult(videos),
      (e: unknown) => current && setError(e instanceof Error ? e.message : 'Loading your Videos failed.'),
    );
    return () => {
      current = false;
    };
  }, [session, page, version]);

  if (error) {
    return (
      <p className="error" role="alert">
        {error}
      </p>
    );
  }
  if (!result) {
    return <p>Loading your Videos…</p>;
  }
  if (result.totalCount === 0) {
    return <p>You have no Videos yet.</p>;
  }

  const pageCount = Math.max(1, Math.ceil(result.totalCount / result.pageSize));
  return (
    <section>
      <table className="videos">
        <thead>
          <tr>
            <th>File name</th>
            <th>Status</th>
            <th>Duration</th>
            <th>Resolution</th>
            <th aria-label="Download" />
          </tr>
        </thead>
        <tbody>
          {result.items.map((video) => (
            <tr key={video.id}>
              <td>{video.fileName}</td>
              <td>
                <span className={`status status-${video.status}`}>{statusLabel(video.status)}</span>
                {video.status === 'Rejected' && <div className="reason">{rejectionText(video.rejectionReason)}</div>}
              </td>
              <td>{formatDuration(video.metadata?.durationSeconds)}</td>
              <td>{formatResolution(video)}</td>
              <td>{video.status === 'Ready' && <DownloadButton video={video} />}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <nav className="pager">
        <button type="button" disabled={page <= 1} onClick={() => onPageChange(page - 1)}>
          Previous
        </button>
        <span>
          Page {page} of {pageCount}
        </span>
        <button type="button" disabled={page >= pageCount} onClick={() => onPageChange(page + 1)}>
          Next
        </button>
      </nav>
    </section>
  );
}

/** Fetches a short-lived download link only when asked, so it never expires on the page. */
function DownloadButton({ video }: { video: Video }) {
  const { session } = useAuth();
  const [error, setError] = useState<string | null>(null);

  async function download() {
    setError(null);
    // Opened before the request so the browser treats it as a response to the click, not a popup.
    const tab = window.open('about:blank', '_blank');
    if (tab) {
      tab.opener = null;
    }
    try {
      const link = await getVideoDownload((url, init) => session.fetch(url, init), video.id);
      if (tab) {
        tab.location.href = link.url;
      } else {
        window.location.assign(link.url);
      }
    } catch (e) {
      tab?.close();
      setError(e instanceof Error ? e.message : 'The download link could not be created.');
    }
  }

  return (
    <>
      <button type="button" className="link" onClick={download}>
        Download
      </button>
      {error && <div className="error">{error}</div>}
    </>
  );
}
