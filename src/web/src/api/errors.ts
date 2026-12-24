/** Validation messages by the request field they are about, keyed as the Api names fields (camelCase). */
export type FieldErrors = Record<string, string[]>;

/** A request the Api refused, with a message fit to show the User. */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    /** The validation messages of a 400, by field; empty for any other error. */
    readonly fieldErrors: FieldErrors = {},
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

interface ProblemDetails {
  title?: string;
  detail?: string;
  errors?: FieldErrors;
}

/** Turns an Api error response, usually RFC 7807 problem details, into an ApiError. */
export async function readApiError(response: Response): Promise<ApiError> {
  let problem: ProblemDetails = {};
  try {
    problem = (await response.json()) as ProblemDetails;
  } catch {
    // Not JSON: fall back to the status.
  }

  const fieldErrors = problem.errors ?? {};
  const validationMessages = Object.values(fieldErrors).flat();
  const message =
    validationMessages.length > 0
      ? validationMessages.join(' ')
      : (problem.detail ?? problem.title ?? `The request failed (${response.status}).`);
  return new ApiError(message, response.status, fieldErrors);
}
