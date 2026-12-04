import { inject } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthService } from './auth.service';

function hasRequiredRole(userRole: string | undefined, expectedRoles?: string[]): boolean {
  if (!expectedRoles || expectedRoles.length === 0) {
    return true;
  }

  const normalizedRole = (userRole || '').toUpperCase();
  if (!normalizedRole) {
    return false;
  }

  if (normalizedRole === 'ADMIN') {
    return true;
  }

  return expectedRoles.some(r => r.toUpperCase() === normalizedRole);
}

function redirectToLogin(router: Router, returnUrl: string): UrlTree {
  return router.createUrlTree(['/auth/login'], { queryParams: { returnUrl } });
}

export const authGuard: CanActivateFn = (route, state) => {
  const authService = inject(AuthService);
  const router = inject(Router);
  const expectedRoles = route.data?.['roles'] as string[] | undefined;

  const currentToken = authService.token();
  const currentUser = authService.currentUser();

  if (!currentToken || !currentUser || currentToken.includes('demo_token')) {
    if (currentToken?.includes('demo_token')) {
      authService.clearSession();
    }

    if (authService.getRefreshToken()) {
      return authService.refreshAccessToken().pipe(
        map(res => (hasRequiredRole(res.role, expectedRoles) ? true : router.createUrlTree(['/']))),
        catchError(() => {
          authService.clearSession();
          return of(redirectToLogin(router, state.url));
        })
      );
    }

    authService.clearSession();
    return redirectToLogin(router, state.url);
  }

  if (authService.isTokenExpired(currentToken)) {
    if (authService.getRefreshToken()) {
      return authService.refreshAccessToken().pipe(
        map(res => (hasRequiredRole(res.role, expectedRoles) ? true : router.createUrlTree(['/']))),
        catchError(() => {
          authService.clearSession();
          return of(redirectToLogin(router, state.url));
        })
      );
    }

    authService.clearSession();
    return redirectToLogin(router, state.url);
  }

  if (!hasRequiredRole(authService.currentRole(), expectedRoles)) {
    return router.createUrlTree(['/']);
  }

  return true;
};
