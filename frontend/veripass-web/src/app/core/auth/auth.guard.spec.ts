import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { authGuard } from './auth.guard';
import { AuthService } from './auth.service';

function makeJwtWithExp(expOffsetSeconds: number): string {
  const header = btoa(JSON.stringify({ alg: 'HS256', typ: 'JWT' }));
  const payload = btoa(JSON.stringify({ sub: 'u-1', exp: Math.floor(Date.now() / 1000) + expOffsetSeconds }));
  return `${header}.${payload}.signature`;
}

describe('authGuard security behavior', () => {
  let router: Router;
  let authService: AuthService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();

    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    });

    router = TestBed.inject(Router);
    authService = TestBed.inject(AuthService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('redirects unauthenticated visitors on portal routes to /auth/login without creating demo sessions', () => {
    for (const url of ['/supplier/dashboard', '/buyer/dashboard', '/verifier/dashboard', '/admin/dashboard']) {
      const route = { data: { roles: ['SUPPLIER'] } } as unknown as ActivatedRouteSnapshot;
      const state = { url } as RouterStateSnapshot;

      const result = TestBed.runInInjectionContext(() => authGuard(route, state));
      expect(result instanceof UrlTree).toBeTrue();
      expect(router.serializeUrl(result as UrlTree)).toContain('/auth/login');
      expect(authService.isAuthenticated()).toBeFalse();
      expect(authService.token()).toBeNull();
    }
  });

  it('rejects .demo_token sessions and redirects to /auth/login', () => {
    const demoJwt = 'eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.demo_token';
    localStorage.setItem('veripass_token', demoJwt);
    authService.token.set(demoJwt);
    authService.currentUser.set({
      id: '99999999-0000-0000-0000-000000000001',
      email: 'admin@veripass.in',
      firstName: 'Demo',
      lastName: 'User',
      role: 'ADMIN',
      permissions: ['*']
    });

    const route = { data: { roles: ['ADMIN'] } } as unknown as ActivatedRouteSnapshot;
    const state = { url: '/admin/dashboard' } as RouterStateSnapshot;

    const result = TestBed.runInInjectionContext(() => authGuard(route, state));
    expect(result instanceof UrlTree).toBeTrue();
    expect(router.serializeUrl(result as UrlTree)).toContain('/auth/login');
    expect(authService.token()).toBeNull();
    expect(authService.currentUser()).toBeNull();
  });

  it('blocks role mismatch without client-side role escalation', () => {
    const validJwt = makeJwtWithExp(600);
    authService.token.set(validJwt);
    authService.currentUser.set({
      id: 'u-supplier',
      email: 'supplier@acme.in',
      firstName: 'Asha',
      lastName: 'Nair',
      role: 'SUPPLIER',
      permissions: ['PASSPORT_READ']
    });

    const route = { data: { roles: ['VERIFIER', 'ADMIN'] } } as unknown as ActivatedRouteSnapshot;
    const state = { url: '/verifier/dashboard' } as RouterStateSnapshot;

    const result = TestBed.runInInjectionContext(() => authGuard(route, state));
    expect(result instanceof UrlTree).toBeTrue();
    expect(router.serializeUrl(result as UrlTree)).toBe('/');
    expect(authService.currentRole()).toBe('SUPPLIER');
  });

  it('refreshes expired access token when refresh token exists and allows authorized route', async () => {
    const expiredJwt = makeJwtWithExp(-60);
    localStorage.setItem('veripass_token', expiredJwt);
    localStorage.setItem('veripass_refresh_token', 'refresh-xyz');
    authService.token.set(expiredJwt);
    authService.currentUser.set({
      id: 'u-buyer',
      email: 'buyer@corp.in',
      firstName: 'Priya',
      lastName: 'Sen',
      role: 'BUYER',
      permissions: []
    });

    const route = { data: { roles: ['BUYER', 'ADMIN'] } } as unknown as ActivatedRouteSnapshot;
    const state = { url: '/buyer/dashboard' } as RouterStateSnapshot;

    const guardResult = TestBed.runInInjectionContext(() => authGuard(route, state));
    expect(isObservable(guardResult)).toBeTrue();

    const promise = firstValueFrom(guardResult as Observable<boolean | UrlTree>);

    const refreshReq = httpMock.expectOne('http://localhost:5000/api/v1/auth/refresh');
    refreshReq.flush({
      accessToken: makeJwtWithExp(900),
      refreshToken: 'refresh-rotated-2',
      userId: 'u-buyer',
      email: 'buyer@corp.in',
      fullName: 'Priya Sen',
      role: 'BUYER',
      permissions: []
    });

    expect(await promise).toBeTrue();
    expect(authService.getRefreshToken()).toBe('refresh-rotated-2');
  });
});

