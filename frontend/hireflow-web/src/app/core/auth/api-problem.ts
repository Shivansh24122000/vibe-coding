import { HttpErrorResponse } from '@angular/common/http';
import { ProblemDetailsPayload } from './auth.models';

/**
 * Normalized API error shape. The HTTP interceptor converts every failed request into this
 * class so components can rely on stable Problem Details fields (`code`, `traceId`, `errors`).
 */
export class ApiProblem extends Error {
  readonly status: number;
  readonly code: string;
  readonly title: string;
  readonly detail: string;
  readonly traceId?: string;
  readonly errors: Readonly<Record<string, readonly string[]>>;

  constructor(payload: ProblemDetailsPayload, status = payload.status ?? 0) {
    super(payload.detail ?? payload.title ?? 'Request failed');
    this.name = 'ApiProblem';
    this.status = status;
    this.code = payload.code ?? 'REQUEST_FAILED';
    this.title = payload.title ?? 'Request failed';
    this.detail = payload.detail ?? 'The request could not be completed.';
    this.traceId = payload.traceId;
    this.errors = payload.errors ?? {};
  }

  fieldErrors(field: string): readonly string[] {
    return this.errors[field] ?? [];
  }

  static fromHttpError(error: unknown): ApiProblem {
    if (error instanceof ApiProblem) {
      return error;
    }

    if (error instanceof HttpErrorResponse) {
      if (isProblemDetails(error.error)) {
        return new ApiProblem(error.error, error.status);
      }

      if (error.status === 0) {
        return new ApiProblem(
          {
            status: 0,
            code: 'NETWORK_ERROR',
            title: 'Network error',
            detail: 'Unable to reach the server. Check your connection and try again.',
          },
          0,
        );
      }

      return new ApiProblem(
        {
          status: error.status,
          code: error.status === 401 ? 'UNAUTHENTICATED' : 'REQUEST_FAILED',
          title: error.statusText || 'Request failed',
          detail: error.message || 'The request could not be completed.',
        },
        error.status,
      );
    }

    return new ApiProblem({
      status: 0,
      code: 'UNKNOWN_ERROR',
      title: 'Unexpected error',
      detail: 'Something went wrong. Please try again.',
    });
  }
}

function isProblemDetails(value: unknown): value is ProblemDetailsPayload {
  if (value === null || typeof value !== 'object') {
    return false;
  }

  const record = value as Record<string, unknown>;
  return typeof record['code'] === 'string' || typeof record['title'] === 'string';
}
