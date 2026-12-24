import { useState, type ChangeEvent, type FormEvent, type ReactNode } from 'react';
import { ApiError, type FieldErrors } from '../api/errors';
import { formatTime } from '../common/format';
import { useAuth } from '../auth/AuthContext';
import { submitOperation, type Job } from '../jobs/api';
import { operationLabel } from '../jobs/format';
import type { Video } from '../videos/api';
import {
  buildRequest,
  compressPresets,
  convertContainers,
  crfRange,
  offeredOperations,
  resizeHeightsFor,
  type FormValues,
  type Operation,
} from './operations';

/** The request fields each Operation's form has, so the Api's errors can be shown against them. */
const formFields: Record<Operation, string[]> = {
  ThumbnailExtraction: ['timestampSeconds'],
  Trim: ['startSeconds', 'endSeconds'],
  Convert: ['container'],
  Resize: ['height'],
  AudioExtraction: [],
  Compress: ['crf', 'preset'],
};

/** Lets the User start any Operation this Ready Video can take, one form at a time. */
export function ProcessingPanel({ video, onSubmitted }: { video: Video; onSubmitted: (job: Job) => void }) {
  const offered = offeredOperations(video);
  const [operation, setOperation] = useState<Operation>(
    offered.find((o) => !o.unavailableReason)?.operation ?? 'ThumbnailExtraction',
  );

  return (
    <section className="panel">
      <h2>Process this Video</h2>
      <fieldset className="operations">
        <legend>Operation</legend>
        {offered.map((o) => (
          <label key={o.operation} className={o.unavailableReason ? 'unavailable' : undefined}>
            <input
              type="radio"
              name="operation"
              value={o.operation}
              checked={operation === o.operation}
              disabled={o.unavailableReason != null}
              onChange={() => setOperation(o.operation)}
            />
            {operationLabel(o.operation)}
            {o.unavailableReason && <span className="reason"> — {o.unavailableReason}</span>}
          </label>
        ))}
      </fieldset>
      {/* Keyed so switching Operation starts its form afresh. */}
      <OperationForm key={operation} video={video} operation={operation} onSubmitted={onSubmitted} />
    </section>
  );
}

function initialValues(video: Video, operation: Operation): FormValues {
  const duration = video.metadata?.durationSeconds;
  switch (operation) {
    case 'ThumbnailExtraction':
      return { timestampSeconds: '0' };
    case 'Trim':
      return { startSeconds: '0', endSeconds: duration != null ? String(duration) : '' };
    case 'Convert':
      // Converting to the Video's own container is allowed but rarely wanted.
      return { container: video.metadata?.container === 'mp4' ? 'webm' : 'mp4' };
    case 'Resize':
      return { height: String(resizeHeightsFor(video)[0] ?? '') };
    case 'AudioExtraction':
      return {};
    case 'Compress':
      return { crf: String(crfRange.default), preset: 'medium' };
  }
}

type Submission = { kind: 'idle' } | { kind: 'sending' } | { kind: 'sent'; job: Job };

function OperationForm({
  video,
  operation,
  onSubmitted,
}: {
  video: Video;
  operation: Operation;
  onSubmitted: (job: Job) => void;
}) {
  const { session } = useAuth();
  const [values, setValues] = useState<FormValues>(() => initialValues(video, operation));
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({});
  const [formError, setFormError] = useState<string | null>(null);
  const [submission, setSubmission] = useState<Submission>({ kind: 'idle' });

  const setField = (field: string, value: string) => setValues((v) => ({ ...v, [field]: value }));

  /** Splits errors into those shown on this form's fields and the rest, shown for the whole form. */
  function showErrors(errors: FieldErrors, fallback: string) {
    const fields = formFields[operation];
    const onFields: FieldErrors = {};
    const rest: string[] = [];
    for (const [field, messages] of Object.entries(errors)) {
      if (fields.includes(field)) {
        onFields[field] = messages;
      } else {
        rest.push(...messages);
      }
    }
    setFieldErrors(onFields);
    setFormError(rest.length > 0 ? rest.join(' ') : Object.keys(onFields).length > 0 ? null : fallback);
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    setFieldErrors({});
    setFormError(null);

    const built = buildRequest(video, operation, values);
    if (!built.ok) {
      showErrors(built.fieldErrors, '');
      return;
    }

    setSubmission({ kind: 'sending' });
    try {
      const job = await submitOperation(session.fetch, video.id, operation, built.body);
      setSubmission({ kind: 'sent', job });
      onSubmitted(job);
    } catch (e) {
      setSubmission({ kind: 'idle' });
      if (e instanceof ApiError) {
        showErrors(e.fieldErrors, e.message);
      } else {
        setFormError(e instanceof Error ? e.message : 'Starting the Job failed.');
      }
    }
  }

  const duration = video.metadata?.durationSeconds;
  const timeHint = 'Seconds, or m:ss.';
  const fieldProps = (field: string) => ({ field, errors: fieldErrors[field] });
  // Binds an input to its value, and ties it to its hint and errors so assistive technology reads them with it.
  const inputProps = (field: string) => ({
    id: field,
    value: values[field] ?? '',
    onChange: (e: ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setField(field, e.target.value),
    'aria-describedby': `${field}-hint ${field}-error`,
    'aria-invalid': fieldErrors[field] ? true : undefined,
  });
  const textInput = (field: string) => <input {...inputProps(field)} />;
  const beforeEnd = duration != null ? `${timeHint} Before ${formatTime(duration)}.` : timeHint;
  const noLaterThanEnd = duration != null ? `${timeHint} No later than ${formatTime(duration)}.` : timeHint;

  return (
    <form className="operation-form" onSubmit={submit} noValidate>
      {operation === 'ThumbnailExtraction' && (
        <Field label="Timestamp" hint={beforeEnd} {...fieldProps('timestampSeconds')}>
          {textInput('timestampSeconds')}
        </Field>
      )}

      {operation === 'Trim' && (
        <>
          <Field label="Start" hint={timeHint} {...fieldProps('startSeconds')}>
            {textInput('startSeconds')}
          </Field>
          <Field label="End" hint={noLaterThanEnd} {...fieldProps('endSeconds')}>
            {textInput('endSeconds')}
          </Field>
        </>
      )}

      {operation === 'Convert' && (
        <Field label="Container" {...fieldProps('container')}>
          <select {...inputProps('container')}>
            {convertContainers.map((c) => (
              <option key={c.value} value={c.value}>
                {c.label}
              </option>
            ))}
          </select>
        </Field>
      )}

      {operation === 'Resize' && (
        <Field label="Height" hint="The width follows, keeping the aspect ratio." {...fieldProps('height')}>
          <select {...inputProps('height')}>
            {resizeHeightsFor(video).map((h) => (
              <option key={h} value={h}>
                {h}p
              </option>
            ))}
          </select>
        </Field>
      )}

      {operation === 'AudioExtraction' && <p>Writes the Video's audio as an MP3.</p>}

      {operation === 'Compress' && (
        <>
          <Field
            label={`CRF (${crfRange.min}–${crfRange.max})`}
            hint="Lower keeps more quality in a larger file."
            {...fieldProps('crf')}
          >
            <input
              {...inputProps('crf')}
              type="number"
              min={crfRange.min}
              max={crfRange.max}
              step={1}
            />
          </Field>
          <Field label="Preset" hint="Slower makes a smaller file at the same quality." {...fieldProps('preset')}>
            <select {...inputProps('preset')}>
              {compressPresets.map((p) => (
                <option key={p} value={p}>
                  {p}
                </option>
              ))}
            </select>
          </Field>
        </>
      )}

      <button type="submit" disabled={submission.kind === 'sending'}>
        Start {operationLabel(operation)}
      </button>
      {formError && (
        <p className="error" role="alert">
          {formError}
        </p>
      )}
      {submission.kind === 'sent' && <p className="notice">Started. Its Job is below.</p>}
    </form>
  );
}

function Field({
  field,
  label,
  hint,
  errors,
  children,
}: {
  field: string;
  label: string;
  hint?: string;
  errors?: string[];
  children: ReactNode;
}) {
  return (
    <div className={errors ? 'field invalid' : 'field'}>
      <label htmlFor={field}>{label}</label>
      {children}
      {hint && (
        <div className="reason" id={`${field}-hint`}>
          {hint}
        </div>
      )}
      {errors && (
        <div className="error" id={`${field}-error`}>
          {errors.map((message) => (
            <div key={message}>{message}</div>
          ))}
        </div>
      )}
    </div>
  );
}
