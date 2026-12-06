import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';
import {
  getUserFriendlyApiError,
  isSafeUserMessage,
  logSafeErrorDiagnostics
} from './api-error.util';

/**
 * Sanitizes unrecovered HTTP errors before they reach components or observers,
 * ensuring server stack traces, raw exception strings, and internal URLs
 * cannot accidentally leak into UI bindings while logging safe diagnostics.
 */
export const apiErrorInterceptor: HttpInterceptorFn = (req, next) => {
  return next(req).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse)) {
        return throwError(() => error);
      }

      logSafeErrorDiagnostics(`${req.method} request failed`, error);

      const friendly = getUserFriendlyApiError(error);
      let sanitizedBody = error.error;

      if (error.status === 0 || error.status >= 500) {
        sanitizedBody = { message: friendly };
      } else if (typeof error.error === 'string' && !isSafeUserMessage(error.error)) {
        sanitizedBody = { message: friendly };
      } else if (error.error && typeof error.error === 'object') {
        const record = { ...(error.error as Record<string, unknown>) };
        let modified = false;
        for (const key of ['message', 'detail', 'title', 'stackTrace', 'innerException']) {
          if (key in record) {
            if (key === 'stackTrace' || key === 'innerException') {
              delete record[key];
              modified = true;
            } else if (typeof record[key] === 'string' && !isSafeUserMessage(record[key])) {
              record[key] = key === 'title' ? record[key] : friendly;
              modified = true;
            }
          }
        }
        if (modified) {
          sanitizedBody = record;
        }
      }

      const sanitizedError = new HttpErrorResponse({
        error: sanitizedBody,
        headers: error.headers,
        status: error.status,
        statusText: error.statusText,
        url: error.url ?? undefined
      });

      return throwError(() => sanitizedError);
    })
  );
};
