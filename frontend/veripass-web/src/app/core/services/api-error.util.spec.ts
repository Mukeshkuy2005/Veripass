import { HttpClient, HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { apiErrorInterceptor } from './api-error.interceptor';
import { getUserFriendlyApiError, isSafeUserMessage } from './api-error.util';
import { LoginComponent } from '../../features/auth/login/login.component';
import { AuthService } from '../auth/auth.service';
import { throwError } from 'rxjs';

describe('API Error Sanitization & Friendly Messaging', () => {
  describe('isSafeUserMessage', () => {
    it('allows clean human-readable messages', () => {
      expect(isSafeUserMessage('This GSTIN is already registered with another account.')).toBeTrue();
      expect(isSafeUserMessage('Invalid email or password.')).toBeTrue();
    });

    it('rejects URLs, API routes, Angular HttpError wrappers, stack traces, and SQL leaks', () => {
      expect(isSafeUserMessage('Http failure response for http://localhost:5000/api/v1/suppliers: 500 Server Error')).toBeFalse();
      expect(isSafeUserMessage('Error calling /api/v1/auth/login')).toBeFalse();
      expect(isSafeUserMessage('Failed at /api/v1/businesses/123/documents')).toBeFalse();
      expect(isSafeUserMessage('System.InvalidOperationException: Sequence contains no elements\n   at VeriPass.API.Controllers.SuppliersController.Get()')).toBeFalse();
      expect(isSafeUserMessage('Npgsql.PostgresException (0x80004005): 42P01: relation "businesses" does not exist')).toBeFalse();
      expect(isSafeUserMessage('Error in C:\\Veripass\\backend\\Controllers\\AuthController.cs:line 84')).toBeFalse();
      expect(isSafeUserMessage('{"type":"https://tools.ietf.org/html/rfc7231"}')).toBeFalse();
      expect(isSafeUserMessage('[object Object]')).toBeFalse();
    });
  });

  describe('getUserFriendlyApiError', () => {
    const makeHttpError = (status: number, body: unknown = {}, url = 'http://localhost:5000/api/v1/suppliers'): HttpErrorResponse =>
      new HttpErrorResponse({ status, statusText: 'Error', error: body, url });

    it('maps network failure (status 0) without exposing localhost or URL', () => {
      const msg = getUserFriendlyApiError(makeHttpError(0, null, 'http://localhost:5000/api/v1/auth/login'));
      expect(msg).not.toContain('localhost');
      expect(msg).not.toContain('/api/');
      expect(msg).not.toContain('Http failure response');
      expect(msg).toContain('Unable to connect');
    });

    it('maps all standard HTTP failure codes to friendly non-technical messages', () => {
      expect(getUserFriendlyApiError(makeHttpError(400, {}))).toBe('Please check your input and try again.');
      expect(getUserFriendlyApiError(makeHttpError(401, {}))).toBe('Your session has expired. Please sign in again.');
      expect(getUserFriendlyApiError(makeHttpError(403, {}))).toContain('Access denied');
      expect(getUserFriendlyApiError(makeHttpError(404, {}))).toBe('The requested item could not be found.');
      expect(getUserFriendlyApiError(makeHttpError(409, {}))).toContain('conflicts with the current data state');
      expect(getUserFriendlyApiError(makeHttpError(422, {}))).toContain('could not be validated');
      expect(getUserFriendlyApiError(makeHttpError(429, {}))).toContain('Too many requests');
      expect(getUserFriendlyApiError(makeHttpError(500, {}))).toBe('Something went wrong on our end. Please try again later.');
      expect(getUserFriendlyApiError(makeHttpError(502, {}))).toContain('temporarily unavailable');
      expect(getUserFriendlyApiError(makeHttpError(503, {}))).toContain('temporarily unavailable');
      expect(getUserFriendlyApiError(makeHttpError(504, {}))).toContain('temporarily unavailable');
      expect(getUserFriendlyApiError(makeHttpError(418, {}))).toBe('An unexpected error occurred. Please try again.');
    });

    it('never exposes backend messages or stack traces on 500+ errors', () => {
      const err = makeHttpError(500, {
        message: 'Failure querying http://localhost:5000/api/v1/suppliers',
        detail: 'System.NullReferenceException at C:\\Veripass\\Service.cs:line 99'
      });
      const msg = getUserFriendlyApiError(err);
      expect(msg).toBe('Something went wrong on our end. Please try again later.');
      expect(msg).not.toContain('localhost');
      expect(msg).not.toContain('/api/v1');
      expect(msg).not.toContain('NullReferenceException');
    });

    it('preserves safe business and field-level validation messages on 4xx errors', () => {
      const domainErr = makeHttpError(400, { message: 'A business with this GSTIN is already registered.' });
      expect(getUserFriendlyApiError(domainErr)).toBe('A business with this GSTIN is already registered.');

      const validationErr = makeHttpError(422, {
        title: 'Validation error.',
        errors: {
          email: ['Please enter a valid work email address.'],
          gstin: ['GSTIN must be 15 alphanumeric characters.']
        }
      });
      const msg = getUserFriendlyApiError(validationErr);
      expect(msg).toContain('Please enter a valid work email address.');
      expect(msg).toContain('GSTIN must be 15 alphanumeric characters.');
    });

    it('scrubs unsafe 4xx messages containing API routes or exception types', () => {
      const unsafe404 = makeHttpError(404, { message: 'No route matched /api/v1/businesses/abc-123' });
      const msg = getUserFriendlyApiError(unsafe404);
      expect(msg).toBe('The requested item could not be found.');
      expect(msg).not.toContain('/api/v1');
    });

    it('handles unknown non-HTTP runtime errors safely without leaking raw Error.message', () => {
      const msg = getUserFriendlyApiError(new Error('Failed fetch at http://localhost:5000/api/v1/suppliers'));
      expect(msg).toBe('An unexpected error occurred. Please try again.');
    });
  });

  describe('apiErrorInterceptor', () => {
    let http: HttpClient;
    let httpMock: HttpTestingController;

    beforeEach(() => {
      TestBed.configureTestingModule({
        providers: [
          provideHttpClient(withInterceptors([apiErrorInterceptor])),
          provideHttpClientTesting()
        ]
      });
      http = TestBed.inject(HttpClient);
      httpMock = TestBed.inject(HttpTestingController);
    });

    afterEach(() => {
      httpMock.verify();
    });

    it('scrubs raw 500 error body and logs diagnostics without sensitive data', () => {
      const consoleSpy = spyOn(console, 'error');
      let caught: HttpErrorResponse | undefined;

      http.post('http://localhost:5000/api/v1/suppliers', { pan: 'ABCDE1234F', password: 'secret' }).subscribe({
        error: (err) => (caught = err)
      });

      const req = httpMock.expectOne('http://localhost:5000/api/v1/suppliers');
      req.flush(
        { detail: 'NpgsqlException at System.Data.SqlClient', stackTrace: 'at Line 12' },
        { status: 500, statusText: 'Internal Server Error' }
      );

      expect(caught).toBeDefined();
      expect(caught!.status).toBe(500);
      expect(caught!.error).toEqual({ message: 'Something went wrong on our end. Please try again later.' });
      expect(consoleSpy).toHaveBeenCalled();
      const loggedPayload = JSON.stringify(consoleSpy.calls.mostRecent().args);
      expect(loggedPayload).not.toContain('ABCDE1234F');
      expect(loggedPayload).not.toContain('secret');
    });
  });

  describe('LoginComponent error rendering', () => {
    it('displays a clean error banner when sign-in fails with 500 and never exposes endpoint URLs', () => {
      const mockAuth = jasmine.createSpyObj<AuthService>('AuthService', ['login', 'verifyMfaLogin', 'sendMfaSettingsOtp']);
      mockAuth.login.and.returnValue(
        throwError(() => new HttpErrorResponse({
          status: 500,
          statusText: 'Internal Server Error',
          url: 'http://localhost:5000/api/v1/auth/login',
          error: { message: 'Exception at /api/v1/auth/login' }
        }))
      );

      TestBed.configureTestingModule({
        imports: [LoginComponent],
        providers: [
          provideRouter([]),
          { provide: AuthService, useValue: mockAuth }
        ]
      });

      const fixture = TestBed.createComponent(LoginComponent);
      const component = fixture.componentInstance;
      component.email = 'user@example.com';
      component.password = 'Password123!';
      fixture.detectChanges();

      component.handleInitialSignIn();
      fixture.detectChanges();

      const displayed = component.errorMessage() || '';
      expect(displayed).toBeTruthy();
      expect(displayed).not.toContain('http://');
      expect(displayed).not.toContain('localhost');
      expect(displayed).not.toContain('/api/v1');
      expect(displayed).not.toContain('Http failure response');
    });

    it('displays a clean connection error when sign-in fails with network status 0', () => {
      const mockAuth = jasmine.createSpyObj<AuthService>('AuthService', ['login', 'verifyMfaLogin', 'sendMfaSettingsOtp']);
      mockAuth.login.and.returnValue(
        throwError(() => new HttpErrorResponse({
          status: 0,
          statusText: 'Unknown Error',
          url: 'http://localhost:5000/api/v1/auth/login'
        }))
      );

      TestBed.configureTestingModule({
        imports: [LoginComponent],
        providers: [
          provideRouter([]),
          { provide: AuthService, useValue: mockAuth }
        ]
      });

      const fixture = TestBed.createComponent(LoginComponent);
      const component = fixture.componentInstance;
      component.email = 'user@example.com';
      component.password = 'Password123!';
      fixture.detectChanges();

      component.handleInitialSignIn();
      fixture.detectChanges();

      const displayed = component.errorMessage() || '';
      expect(displayed).toBe('Unable to reach the sign-in service. Please check your connection and try again.');
      expect(displayed).not.toContain('http://');
      expect(displayed).not.toContain('localhost');
      expect(displayed).not.toContain(':5000');
    });
  });
});
