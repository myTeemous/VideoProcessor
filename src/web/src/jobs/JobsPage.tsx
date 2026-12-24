import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router';
import { useAuth } from '../auth/AuthContext';
import { AppHeader } from '../common/AppHeader';
import { listVideos, type Video } from '../videos/api';
import { jobStatuses, type JobStatus } from './api';
import { JobList } from './JobList';

// The Api's largest page of Videos. The Video filter offers the newest this many; a link can still filter by any.
const videoChoices = 100;

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * All the User's Jobs, filterable by Video and status. The filters live in the URL, so a filtered list can be linked.
 */
export function JobsPage() {
  const { session } = useAuth();
  const [params, setParams] = useSearchParams();
  const [videos, setVideos] = useState<Video[]>([]);

  const videoIdParam = params.get('videoId');
  // Anything else in the URL would only get the Api's 400 for a malformed id.
  const videoId = videoIdParam && guid.test(videoIdParam) ? videoIdParam : undefined;
  const statusParam = params.get('status');
  const status = jobStatuses.find((s) => s === statusParam);

  useEffect(() => {
    let current = true;
    // Only names for the filter and the list; without them the Jobs still show.
    listVideos(session.fetch, 1, videoChoices).then(
      // Only Ready Videos can have Jobs.
      (page) => current && setVideos(page.items.filter((v) => v.status === 'Ready')),
      () => {},
    );
    return () => {
      current = false;
    };
  }, [session]);

  const videoNames = useMemo(() => new Map(videos.map((v) => [v.id, v.fileName])), [videos]);

  function setFilter(name: 'videoId' | 'status', value: string) {
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        if (value) {
          next.set(name, value);
        } else {
          next.delete(name);
        }
        return next;
      },
      { replace: true },
    );
  }

  return (
    <>
      <AppHeader />
      <main>
        <h2>Your Jobs</h2>
        <div className="filters">
          <label>
            Video
            <select value={videoId ?? ''} onChange={(e) => setFilter('videoId', e.target.value)}>
              <option value="">All Videos</option>
              {videoId && !videoNames.has(videoId) && <option value={videoId}>This Video</option>}
              {videos.map((v) => (
                <option key={v.id} value={v.id}>
                  {v.fileName}
                </option>
              ))}
            </select>
          </label>
          <label>
            Status
            <select value={status ?? ''} onChange={(e) => setFilter('status', e.target.value as JobStatus | '')}>
              <option value="">Any status</option>
              {jobStatuses.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>
          </label>
        </div>
        <JobList key={`${videoId}|${status}`} videoId={videoId} status={status} videoNames={videoNames} />
      </main>
    </>
  );
}
