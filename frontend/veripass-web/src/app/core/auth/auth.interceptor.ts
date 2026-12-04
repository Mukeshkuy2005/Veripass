import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

const AUTH_SKIP_REFRESH_PATHS = [
  '/auth/login',
  '/auth/register',
  '/auth/refresh',
  '/auth/logout',
  '/auth/mfa/verify-login'
];

function shouldSkipRefresh(url: string): boolean {
  return AUTH_SKIP_REFRESH_PATHS.some(path => url.includes(path));
}

function withAccessToken(req: HttpRequest<unknown>, token: string | null): HttpRequest<unknown> {
  if (!token) return req;
  return req.clone({
    headers: req.headers.set('Authorization', `Bearer ${token}`)
  });
}

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const authService = inject(AuthService);
  const token = authService.token();
  const authReq = withAccessToken(req, token);

  return next(authReq).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        !shouldSkipRefresh(req.url)
      ) {
        if (!authService.getRefreshToken()) {
          if (token) {
            authService.clearSessionAndRedirect();
          }
          return throwError(() => error);
        }

        return authService.refreshAccessToken().pipe(
          switchMap(res => next(withAccessToken(req, res.accessToken))),
          catchError(refreshError => {
            authService.clearSessionAndRedirect();
            return throwError(() => refreshError);
          })
        );
      }

      return throwError(() => error);
    })
  );
};
