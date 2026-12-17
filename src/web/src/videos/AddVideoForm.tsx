import { useRef, useState, type FormEvent } from 'react';
import { useAuth } from '../auth/AuthContext';
import { addVideo, type BlockUploader } from './addVideo';
import type { Video } from './api';
import { rejectionText } from './format';

// The Azure SDK is large; load it only when a Video is added.
const uploadBlocks: BlockUploader = (...args) => import('./uploadBlocks').then((m) => m.uploadBlocks(...args));

type Step =
  | { kind: 'idle' }
  | { kind: 'uploading'; fraction: number }
  | { kind: 'confirming' }
  | { kind: 'done'; video: Video }
  | { kind: 'failed'; message: string };

/** Picks a video file and adds it as a Video: Upload slot, block upload with progress, then Confirm. */
export function AddVideoForm({ onAdded }: { onAdded: (video: Video) => void }) {
  const { session } = useAuth();
  const [file, setFile] = useState<File | null>(null);
  const [step, setStep] = useState<Step>({ kind: 'idle' });
  const input = useRef<HTMLInputElement>(null);
  const busy = step.kind === 'uploading' || step.kind === 'confirming';

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!file) {
      return;
    }

    setStep({ kind: 'uploading', fraction: 0 });
    try {
      const video = await addVideo({ fetch: (url, init) => session.fetch(url, init), uploadBlocks }, file, (fraction) =>
        setStep(fraction >= 1 ? { kind: 'confirming' } : { kind: 'uploading', fraction }),
      );
      setStep({ kind: 'done', video });
      setFile(null);
      if (input.current) {
        input.current.value = '';
      }
      onAdded(video);
    } catch (e) {
      setStep({ kind: 'failed', message: e instanceof Error ? e.message : 'Adding the Video failed.' });
    }
  }

  return (
    <section className="add-video">
      <h2>Add a Video</h2>
      <form onSubmit={submit}>
        <input
          ref={input}
          type="file"
          accept="video/*"
          disabled={busy}
          onChange={(e) => {
            setFile(e.target.files?.[0] ?? null);
            setStep({ kind: 'idle' });
          }}
        />
        <button type="submit" disabled={!file || busy}>
          Add Video
        </button>
      </form>

      {step.kind === 'uploading' && (
        <div className="progress">
          <progress max={1} value={step.fraction} aria-label="Uploading" />
          <span>Uploading… {Math.floor(step.fraction * 100)}%</span>
        </div>
      )}
      {step.kind === 'confirming' && <p>Checking the file…</p>}
      {step.kind === 'done' && step.video.status === 'Ready' && (
        <p className="notice">{step.video.fileName} is Ready.</p>
      )}
      {step.kind === 'done' && step.video.status === 'Rejected' && (
        <p className="error" role="alert">
          {step.video.fileName} was Rejected: {rejectionText(step.video.rejectionReason)}
        </p>
      )}
      {step.kind === 'failed' && (
        <p className="error" role="alert">
          {step.message}
        </p>
      )}
    </section>
  );
}
