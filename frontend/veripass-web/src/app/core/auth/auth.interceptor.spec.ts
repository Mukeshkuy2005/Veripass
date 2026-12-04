import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from './auth.service';
import { authInterceptor } from './auth.interceptor';

describe('AuthService and authInterceptor', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;
  let authService: AuthService;
  let router: Router;

  beforeEach(() => {
    localStorage.clear();

    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting()
      ]
    });

    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
    authService = TestBed.inject(AuthService);
    router = TestBed.inject(Router);
    spyOn(router, 'navigate').and.returnValue(Promise.resolve(true));
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('stores both accessToken and refreshToken on login and attaches Bearer header without X-Organization-Id', () => {
    authService.login({ email: 'user@veripass.in', password: 'Password@123' }).subscribe();

    const loginReq = httpMock.expectOne('http://localhost:5000/api/v1/auth/login');
    expect(loginReq.request.method).toBe('POST');
    loginReq.flush({
      accessToken: 'access-1',
      refreshToken: 'refresh-1',
      userId: 'u-1',
      email: 'user@veripass.in',
      fullName: 'Test User',
      organizationId: 'org-1',
      organizationName: 'Acme Corp',
      role: 'SUPPLIER',
      permissions: ['PASSPORT_READ']
    });

    expect(authService.token()).toBe('access-1');
    expect(authService.getRefreshToken()).toBe('refresh-1');

    http.get('http://localhost:5000/api/v1/auth/me').subscribe();
    const meReq = httpMock.expectOne('http://localhost:5000/api/v1/auth/me');
    expect(meReq.request.headers.get('Authorization')).toBe('Bearer access-1');
    expect(meReq.request.headers.has('X-Organization-Id')).toBeFalse();
    meReq.flush({});
  });

  it('deduplicates concurrent 401 refresh requests and retries both requests with rotated access token', () => {
    localStorage.setItem('veripass_token', 'expired-access');
    localStorage.setItem('veripass_refresh_token', 'valid-refresh-1');
    authService.token.set('expired-access');

    let res1: any;
    let res2: any;

    http.get('http://localhost:5000/api/v1/suppliers').subscribe(r => (res1 = r));
    http.get('http://localhost:5000/api/v1/businesses').subscribe(r => (res2 = r));

    const req1 = httpMock.expectOne('http://localhost:5000/api/v1/suppliers');
    const req2 = httpMock.expectOne('http://localhost:5000/api/v1/businesses');

    req1.flush({ message: 'Expired' }, { status: 401, statusText: 'Unauthorized' });
    req2.flush({ message: 'Expired' }, { status: 401, statusText: 'Unauthorized' });

    // Exactly ONE refresh request should be sent for both concurrent 401s
    const refreshReq = httpMock.expectOne('http://localhost:5000/api/v1/auth/refresh');
    expect(refreshReq.request.body).toEqual({ refreshToken: 'valid-refresh-1' });
    refreshReq.flush({
      accessToken: 'rotated-access-2',
      refreshToken: 'rotated-refresh-2',
      userId: 'u-1',
      email: 'user@veripass.in',
      fullName: 'Test User',
      role: 'SUPPLIER',
      permissions: []
    });

    const retry1 = httpMock.expectOne('http://localhost:5000/api/v1/suppliers');
    const retry2 = httpMock.expectOne('http://localhost:5000/api/v1/businesses');

    expect(retry1.request.headers.get('Authorization')).toBe('Bearer rotated-access-2');
    expect(retry2.request.headers.get('Authorization')).toBe('Bearer rotated-access-2');

    retry1.flush({ ok: 1 });
    retry2.flush({ ok: 2 });

    expect(res1).toEqual({ ok: 1 });
    expect(res2).toEqual({ ok: 2 });
    expect(authService.getRefreshToken()).toBe('rotated-refresh-2');
  });

  it('clears session and redirects to login when refresh fails', () => {
    localStorage.setItem('veripass_token', 'expired-access');
    localStorage.setItem('veripass_refresh_token', 'revoked-refresh');
    authService.token.set('expired-access');

    let caughtStatus = 0;
    http.get('http://localhost:5000/api/v1/auth/me').subscribe({
      error: err => (caughtStatus = err.status)
    });

    const meReq = httpMock.expectOne('http://localhost:5000/api/v1/auth/me');
    meReq.flush({}, { status: 401, statusText: 'Unauthorized' });

    const refreshReq = httpMock.expectOne('http://localhost:5000/api/v1/auth/refresh');
    refreshReq.flush({ message: 'Invalid refresh token' }, { status: 401, statusText: 'Unauthorized' });

    expect(caughtStatus).toBe(401);
    expect(authService.token()).toBeNull();
    expect(authService.getRefreshToken()).toBeNull();
    expect(router.navigate).toHaveBeenCalledWith(['/auth/login']);
  });

  it('calls backend auth/logout with Bearer and refreshToken and clears local session', () => {
    localStorage.setItem('veripass_token', 'active-access');
    localStorage.setItem('veripass_refresh_token', 'active-refresh');
    authService.token.set('active-access');

    authService.logout();

    expect(authService.token()).toBeNull();
    expect(authService.getRefreshToken()).toBeNull();
    expect(router.navigate).toHaveBeenCalledWith(['/auth/login']);

    const logoutReq = httpMock.expectOne('http://localhost:5000/api/v1/auth/logout');
    expect(logoutReq.request.method).toBe('POST');
    expect(logoutReq.request.headers.get('Authorization')).toBe('Bearer active-access');
    expect(logoutReq.request.body).toEqual({ refreshToken: 'active-refresh' });
    logoutReq.flush({ success: true });
  });
});

