import { HttpErrorResponse } from '@angular/common/http';
import { ErrorHandler, Injectable } from '@angular/core';

export interface ApiErrorOptions {
  /** Custom fallback message if no status-specific or safe server message applies. */
  fallback?: string;
  /** Per-HTTP-status overrides (e.g. `{ 401: 'Invalid email or password.' }` on login). */
  statusMessages?: Partial<Record<number, string>>;
  /**
   * When false, ignores backend error messages and always returns mapped/fallback messages.
   * Defaults to true (safe backend validation/business messages on 4xx are surfaced).
   */
  preferBackendMessage?: boolean;
}

const DEFAULT_STATUS_MESSAGES: Record<number, string> = {
  0: 'Unable to connect to the server. Please check your connection and try again.',
  400: 'Please check your input and try again.',
  401: 'Your session has expired. Please sign in again.',
  403: 'Access denied: you do not have permission to perform this action.',
  404: 'The requested item could not be found.',
  409: 'This request conflicts with the current data state. Please refresh and try again.',
  413: 'The uploaded file exceeds the maximum allowed size.',
  422: 'Some details could not be validated. Please review your input and try again.',
  429: 'Too many requests right now. Please wait a moment and try again.',
  500: 'Something went wrong on our end. Please try again later.',
  502: 'The service is temporarily unavailable. Please try again shortly.',
  503: 'The service is temporarily unavailable. Please try again shortly.',
  504: 'The service is temporarily unavailable. Please try again shortly.'
};

const GENERIC_TITLES = new Set([
  'bad request',
  'unauthorized',
  'forbidden',
  'access forbidden.',
  'access forbidden',
  'not found',
  'resource not found.',
  'resource not found',
  'conflict',
  'unprocessable entity',
  'internal server error',
  'validation error.',
  'validation error',
  'an error occurred while processing your request.'
]);

const UNSAFE_PATTERNS: RegExp[] = [
  /https?:\/\/\S+/i,
  /\blocalhost(?::\d+)?\b/i,
  /\b127\.0\.0\.1(?::\d+)?\b/i,
  /\b0\.0\.0\.0(?::\d+)?\b/i,
  /(?:^|[\s("'])\/api\/v?\d*\/[\w\-./?=&%{}]*/i,
  /Http failure response(?:\s+for)?/i,
  /\bHttpErrorResponse\b/i,
  /(?:^|\n)\s+at\s+[\w.$<>`[\]]+\s*\(/m,
  /\b(?:System|Microsoft|Npgsql|EntityFrameworkCore|FluentValidation|MediatR|Newtonsoft)\.[A-Z][\w.]*/,
  /\b(?:NullReferenceException|InvalidOperationException|ArgumentException|DbUpdateException|SqlException|NpgsqlException|PostgresException|StackOverflowException|TimeoutException|TaskCanceledException|JsonException)\b/,
  /\.(?:cs|ts|js):line\s*\d+/i,
  /[A-Za-z]:\\[\w\\.-]+/,
  /\/(?:app|src|home|var|usr)\/[\w/.-]+/,
  /\b(?:SQLSTATE|relation\s+"[^"]+"\s+does\s+not\s+exist|connection\s+string|Password=|Host=)\b/i,
  /\bSELECT\b.+\bFROM\b|\bINSERT\s+INTO\b|\bUPDATE\s+\w+\s+SET\b|\bDELETE\s+FROM\b/i,
  /\[object Object\]/,
  /<!doctype\s+html|<html[\s>]/i
];

/**
 * Checks whether a message string is safe to display to end users
 * (contains no URLs, API paths, stack traces, SQL, file paths, or raw error objects).
 */
export function isSafeUserMessage(value: unknown): value is string {
  if (typeof value !== 'string') return false;
  const trimmed = value.trim();
  if (!trimmed || trimmed.length > 320) return false;
  if (trimmed.startsWith('{') || trimmed.startsWith('[')) return false;
  if (GENERIC_TITLES.has(trimmed.toLowerCase())) return false;
  return !UNSAFE_PATTERNS.some(pattern => pattern.test(trimmed));
}

function extractValidationErrors(errorsObj: unknown): string | null {
  if (!errorsObj) return null;
  const collected: string[] = [];

  if (Array.isArray(errorsObj)) {
    for (const item of errorsObj) {
      const candidate = typeof item === 'string'
        ? item
        : (item && typeof item === 'object' ? (item as Record<string, unknown>)['message'] ?? (item as Record<string, unknown>)['errorMessage'] : null);
      if (isSafeUserMessage(candidate) && !collected.includes(candidate.trim())) {
        collected.push(candidate.trim());
      }
      if (collected.length >= 3) break;
    }
  } else if (typeof errorsObj === 'object') {
    for (const val of Object.values(errorsObj as Record<string, unknown>)) {
      const list = Array.isArray(val) ? val : [val];
      for (const item of list) {
        if (isSafeUserMessage(item) && !collected.includes(item.trim())) {
          collected.push(item.trim());
        }
        if (collected.length >= 3) break;
      }
      if (collected.length >= 3) break;
    }
  }

  return collected.length > 0 ? collected.join(' ') : null;
}

function extractSafeBackendMessage(error: unknown): string | null {
  if (!error || typeof error !== 'object') return null;

  const httpErr = error as { status?: number; error?: unknown };
  const status = typeof httpErr.status === 'number' ? httpErr.status : undefined;

  // Never surface raw backend messages for server errors (5xx) or network failures (0).
  if (status === 0 || (status !== undefined && status >= 500)) {
    return null;
  }

  const payload = httpErr.error !== undefined ? httpErr.error : error;
  if (typeof payload === 'string') {
    return isSafeUserMessage(payload) ? payload.trim() : null;
  }

  if (!payload || typeof payload !== 'object') return null;
  const record = payload as Record<string, unknown>;

  const validationMsg = extractValidationErrors(record['errors']);
  if (validationMsg) return validationMsg;

  for (const key of ['message', 'detail', 'title']) {
    const candidate = record[key];
    if (isSafeUserMessage(candidate)) {
      return candidate.trim();
    }
  }

  return null;
}

/**
 * Converts any HttpErrorResponse or runtime error into a clean, non-technical
 * user-facing message that never reveals URLs, API routes, or stack traces.
 */
export function getUserFriendlyApiError(error: unknown, options: ApiErrorOptions = {}): string {
  const preferBackend = options.preferBackendMessage ?? true;

  if (error instanceof HttpErrorResponse || (error && typeof error === 'object' && 'status' in error)) {
    const status = typeof (error as { status?: unknown }).status === 'number'
      ? (error as { status: number }).status
      : 0;

    // Network failures (0) and 5xx errors never reveal backend payload details.
    if (status === 0 || status >= 500) {
      return options.statusMessages?.[status]
        ?? (status >= 500 ? options.statusMessages?.[500] : undefined)
        ?? options.fallback
        ?? DEFAULT_STATUS_MESSAGES[status]
        ?? (status >= 500 ? DEFAULT_STATUS_MESSAGES[500] : 'An unexpected error occurred. Please try again.');
    }

    if (preferBackend) {
      const safeBackend = extractSafeBackendMessage(error);
      if (safeBackend) {
        return safeBackend;
      }
    }

    if (options.statusMessages?.[status]) {
      return options.statusMessages[status]!;
    }

    if (DEFAULT_STATUS_MESSAGES[status]) {
      return DEFAULT_STATUS_MESSAGES[status];
    }

    return options.fallback || 'An unexpected error occurred. Please try again.';
  }

  return options.fallback || 'An unexpected error occurred. Please try again.';
}

/**
 * Formats safe developer diagnostics for console logging without exposing
 * authorization headers, JWT tokens, passwords, OTPs, PANs, or full PII bodies.
 */
export function logSafeErrorDiagnostics(context: string, error: unknown): void {
  if (error instanceof HttpErrorResponse) {
    let routePath = 'unknown-route';
    if (error.url) {
      try {
        routePath = new URL(error.url, 'http://localhost').pathname;
      } catch {
        routePath = error.url.split('?')[0];
      }
    }
    const correlationId = error.headers?.get('X-Correlation-ID') || undefined;
    console.error(`[VeriPass HTTP ${error.status}] ${context}`, {
      status: error.status,
      path: routePath,
      correlationId
    });
    return;
  }

  const errName = error instanceof Error ? error.name : typeof error;
  console.error(`[VeriPass Error] ${context}`, { type: errName });
}

/**
 * Global Angular ErrorHandler that ensures uncaught exceptions are logged cleanly
 * without leaking sensitive payload values.
 */
@Injectable()
export class GlobalErrorHandler implements ErrorHandler {
  handleError(error: unknown): void {
    logSafeErrorDiagnostics('Unhandled application error', error);
  }
}
