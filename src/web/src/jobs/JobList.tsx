import { useEffect, useRef, useState } from 'react';
import { useAuth } from '../auth/AuthContext';
import { DownloadButton } from '../common/DownloadButton';
import { getOutputDownload, listJobs, needsPolling, type Job, type JobPage, type JobStatus } from './api';
import { describeOutput, describeParameters, formatDateTime, operationLabel } from './format';

const pageSize = 20;
const pollIntervalMs = 3000;

interface JobListProps {
  videoId?: string;
  status?: JobStatus;
  /** File names by Video id; when given, each Job shows its Video's. */
  videoNames?: ReadonlyMap<string, string>;
  /** A new value reloads the list, e.g. after a Job is submitted. */
  reloadKey?: number;
}

/**
 * The User's Jobs, newest first, re-fetched every few seconds while any shown Job is Pending or Processing. Key it by
 * its filter, so a new filter starts again from the first page.
 */
export function JobList({ videoId, status, videoNames, reloadKey = 0 }: JobListProps) {
  const { session } = useAuth();
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<JobPage | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [tick, setTick] = useState(0);
  // The Jobs on screen, read when a poll fails to decide whether to try again.
  const shown = useRef<Job[]>([]);

  // A new Job is the newest, so a reload goes back to the first page, where it is.
  useEffect(() => setPage(1), [reloadKey]);

  useEffect(() => {
    let current = true;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const pollLater = () => {
      timer = setTimeout(() => current && setTick((t) => t + 1), pollIntervalMs);
    };

    listJobs(session.fetch, { page, pageSize, videoId, status }).then(
      (jobs) => {
        if (!current) {
          return;
        }
        // Filtered by Pending or Processing, Jobs leave the list as they finish and can empty a later page.
        const lastPage = Math.max(1, Math.ceil(jobs.totalCount / pageSize));
        if (jobs.items.length === 0 && page > lastPage) {
          setPage(lastPage);
          return;
        }
        shown.current = jobs.items;
        setResult(jobs);
        setError(null);
        if (needsPolling(jobs.items)) {
          pollLater();
        }
      },
      (e: unknown) => {
        if (!current) {
          return;
        }
        setError(e instanceof Error ? e.message : 'Loading your Jobs failed.');
        // Keep trying while the Jobs last shown could still change.
        if (needsPolling(shown.current)) {
          pollLater();
        }
      },
    );
    return () => {
      current = false;
      clearTimeout(timer);
    };
  }, [session, page, videoId, status, reloadKey, tick]);

  const errorLine = error && (
    <p className="error" role="alert">
      {error}
    </p>
  );
  if (!result) {
    return errorLine || <p>Loading Jobs…</p>;
  }
  if (result.totalCount === 0) {
    return (
      <>
        {errorLine}
        <p>{videoId || status ? 'No Jobs match.' : 'You have no Jobs yet.'}</p>
      </>
    );
  }

  const pageCount = Math.max(1, Math.ceil(result.totalCount / result.pageSize));
  return (
    <section>
      {errorLine}
      <table className="videos jobs">
        <thead>
          <tr>
            <th>Operation</th>
            {videoNames && <th>Video</th>}
            <th>Status</th>
            <th>Created</th>
            <th>Output</th>
          </tr>
        </thead>
        <tbody>
          {result.items.map((job) => (
            <tr key={job.id}>
              <td>
                {operationLabel(job.operation)}
                <div className="reason">{describeParameters(job.parameters)}</div>
              </td>
              {videoNames && <td>{videoNames.get(job.videoId) ?? '—'}</td>}
              <td>
                <span className={`status status-${job.status}`}>{job.status}</span>
              </td>
              <td>{formatDateTime(job.createdAt)}</td>
              <td>
                <JobOutput job={job} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <nav className="pager">
        <button type="button" disabled={page <= 1} onClick={() => setPage(page - 1)}>
          Previous
        </button>
        <span>
          Page {page} of {pageCount}
        </span>
        <button type="button" disabled={page >= pageCount} onClick={() => setPage(page + 1)}>
          Next
        </button>
      </nav>
    </section>
  );
}

/** The Job's Output and its download link once Completed, its error once Failed, otherwise its progress. */
function JobOutput({ job }: { job: Job }) {
  const { session } = useAuth();
  if (job.status === 'Failed') {
    return <span className="error">{job.errorMessage ?? 'The Job failed.'}</span>;
  }
  if (job.status === 'Completed' && job.output) {
    return (
      <>
        <div>{describeOutput(job.output)}</div>
        <DownloadButton getLink={() => getOutputDownload(session.fetch, job.id)} label="Download Output" />
      </>
    );
  }
  return <span className="reason">{job.status === 'Pending' ? 'Waiting to start…' : 'Processing…'}</span>;
}
