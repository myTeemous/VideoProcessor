/** A request the Api refused, with a message fit to show the User. */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

interface ProblemDetails {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

/** Turns an Api error response, usually RFC 7807 problem details, into an ApiError. */
export async function readApiError(response: Response): Promise<ApiError> {
  let problem: ProblemDetails = {};
  try {
    problem = (await response.json()) as ProblemDetails;
  } catch {
    // Not JSON: fall back to the status.
  }

  const validationMessages = Object.values(problem.errors ?? {}).flat();
  const message =
    validationMessages.length > 0
      ? validationMessages.join(' ')
      : (problem.detail ?? problem.title ?? `The request failed (${response.status}).`);
  return new ApiError(message, response.status);
}
