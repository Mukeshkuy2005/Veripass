import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap, catchError, of, throwError, shareReplay, finalize } from 'rxjs';
import { ApiService } from '../services/api.service';
import {
  AuthResponseDto,
  UserDto,
  AdminVerifierSummaryDto,
  AdminVerifierDetailDto,
  AdminVerifiersPagedResponse,
  CreateVerifierRequest,
  UpdateVerifierRequest
} from '../models/models';

@Injectable({
  providedIn: 'root'
})
export class AuthService {
  private api = inject(ApiService);
  private http = inject(HttpClient);
  private router = inject(Router);

  private readonly TOKEN_KEY = 'veripass_token';
  private readonly REFRESH_TOKEN_KEY = 'veripass_refresh_token';
  private readonly USER_KEY = 'veripass_user';
  private refreshInFlight$: Observable<AuthResponseDto> | null = null;

  // Angular 19 Signals for reactive state
  currentUser = signal<UserDto | null>(this.getStoredUser());
  token = signal<string | null>(this.getStoredAccessToken());

  isAuthenticated = computed(() => {
    const t = this.token();
    return !!t && !t.includes('demo_token') && !!this.currentUser();
  });
  currentRole = computed(() => this.currentUser()?.role || '');
  currentBusinessId = signal<string>(this.currentUser()?.currentOrganizationId || '');

  constructor() {
    const storedToken = this.token();
    if (storedToken && storedToken.includes('demo_token')) {
      this.clearLocalSession();
    }
  }

  register(data: any): Observable<AuthResponseDto> {
    return this.api.post<AuthResponseDto>('auth/register', data).pipe(
      tap(res => this.handleAuthSuccess(res))
    );
  }

  login(credentials: { email: string; password: string }): Observable<AuthResponseDto> {
    return this.api.post<AuthResponseDto>('auth/login', credentials).pipe(
      tap(res => {
        if (!res.requiresMfa) {
          this.handleAuthSuccess(res);
        }
      })
    );
  }

  verifyMfaLogin(data: { email: string; code: string; ticket?: string }): Observable<AuthResponseDto> {
    return this.api.post<AuthResponseDto>('auth/mfa/verify-login', data).pipe(
      tap(res => this.handleAuthSuccess(res))
    );
  }

  resendMfaOtp(email: string, ticket?: string): Observable<{ success: boolean; message: string }> {
    return this.api.post<{ success: boolean; message: string }>('auth/mfa/send-otp', { email, ticket });
  }

  sendMfaSettingsOtp(email?: string): Observable<{ success: boolean; message: string }> {
    return this.api.post<{ success: boolean; message: string }>('auth/mfa/send-otp', { email });
  }

  forgotPassword(email: string): Observable<{ success: boolean }> {
    return this.api.post<{ success: boolean }>('auth/forgot-password', { email });
  }

  resetPassword(data: { email: string; token: string; newPassword: string }): Observable<{ success: boolean }> {
    return this.api.post<{ success: boolean }>('auth/reset-password', data);
  }

  verifyEmail(data: { email: string; token: string }): Observable<{ success: boolean }> {
    return this.api.post<{ success: boolean }>('auth/verify-email', data);
  }

  sendOtp(phone: string): Observable<{ success: boolean }> {
    return this.api.post<{ success: boolean }>('auth/send-otp', { phone });
  }

  verifyOtp(phone: string, otp: string): Observable<{ success: boolean }> {
    return this.api.post<{ success: boolean }>('auth/verify-otp', { phone, otp });
  }

  isTokenExpired(token: string | null): boolean {
    if (!token || token.includes('demo_token')) return true;
    const parts = token.split('.');
    if (parts.length !== 3) return true;
    try {
      const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
      const padded = base64 + '='.repeat((4 - (base64.length % 4)) % 4);
      const payload = JSON.parse(atob(padded));
      if (typeof payload.exp !== 'number') return false;
      return Date.now() >= payload.exp * 1000;
    } catch {
      return true;
    }
  }

  getRefreshToken(): string | null {
    return localStorage.getItem(this.REFRESH_TOKEN_KEY);
  }

  refreshAccessToken(): Observable<AuthResponseDto> {
    if (this.refreshInFlight$) {
      return this.refreshInFlight$;
    }

    const refreshToken = this.getRefreshToken();
    if (!refreshToken) {
      return throwError(() => new Error('No refresh token available.'));
    }

    this.refreshInFlight$ = this.api.post<AuthResponseDto>('auth/refresh', { refreshToken }).pipe(
      tap(res => this.handleAuthSuccess(res)),
      shareReplay(1),
      finalize(() => {
        this.refreshInFlight$ = null;
      })
    );

    return this.refreshInFlight$;
  }

  clearSession(): void {
    this.clearLocalSession();
  }

  clearSessionAndRedirect(): void {
    this.clearLocalSession();
    this.router.navigate(['/auth/login']);
  }

  logout(): void {
    const refreshToken = this.getRefreshToken();
    const accessToken = this.token();

    this.clearLocalSession();

    if (accessToken && !accessToken.includes('demo_token')) {
      const headers = new HttpHeaders({ Authorization: `Bearer ${accessToken}` });
      this.http
        .post(`${this.api.baseUrl}/auth/logout`, { refreshToken }, { headers })
        .pipe(catchError(() => of(null)))
        .subscribe();
    }

    this.router.navigate(['/auth/login']);
  }

  changePassword(currentPassword: string | null, newPassword: string): Observable<{ success: boolean; message: string }> {
    return this.api.post<{ success: boolean; message: string }>('auth/change-password', { currentPassword, newPassword }).pipe(
      tap(() => {
        const u = this.currentUser();
        if (u) {
          const updated = { ...u, mustChangePassword: false };
          this.currentUser.set(updated);
          localStorage.setItem(this.USER_KEY, JSON.stringify(updated));
        }
      })
    );
  }

  toggleMfa(enable: boolean, method: string = 'EMAIL', verificationCode?: string): Observable<{ mfaEnabled: boolean; method: string; message: string }> {
    return this.api.post<{ mfaEnabled: boolean; method: string; message: string }>('auth/mfa/toggle', {
      enable,
      method,
      verificationCode
    }).pipe(
      tap(res => {
        const u = this.currentUser();
        if (u) {
          const updated = { ...u, mfaEnabled: res.mfaEnabled };
          this.currentUser.set(updated as any);
          localStorage.setItem(this.USER_KEY, JSON.stringify(updated));
        }
      })
    );
  }

  revokeSession(sessionId: string): Observable<{ success: boolean; message: string }> {
    return this.api.post<{ success: boolean; message: string }>('auth/sessions/revoke', { sessionId });
  }

  updateProfile(data: { fullName: string; email: string; phone?: string }): Observable<UserDto> {
    const current = this.currentUser();
    if (!current || !this.isAuthenticated()) {
      return throwError(() => new Error('Authentication required.'));
    }

    const parts = (data.fullName || '').trim().split(' ');
    const firstName = parts[0] || current.firstName;
    const lastName = parts.slice(1).join(' ') || current.lastName || '';

    return this.api.put<UserDto>('auth/profile', {
      fullName: data.fullName.trim(),
      email: data.email.trim(),
      phone: data.phone?.trim()
    }).pipe(
      tap((saved) => {
        if (saved) {
          const finalUser: UserDto = {
            ...current,
            ...saved,
            firstName: saved.firstName || firstName,
            lastName: saved.lastName ?? lastName,
            fullName: `${saved.firstName || firstName} ${saved.lastName ?? lastName}`.trim()
          };
          this.currentUser.set(finalUser);
          localStorage.setItem(this.USER_KEY, JSON.stringify(finalUser));
        }
      })
    );
  }

  // Admin Verifier Management Endpoints
  getVerifiers(search?: string, status?: string, page = 1, pageSize = 20): Observable<AdminVerifiersPagedResponse> {
    const params: any = { page, pageSize };
    if (search) params.search = search;
    if (status && status !== 'ALL') params.status = status;
    return this.api.get<AdminVerifiersPagedResponse>('admin/verifiers', params);
  }

  getVerifierById(id: string): Observable<AdminVerifierDetailDto> {
    return this.api.get<AdminVerifierDetailDto>(`admin/verifiers/${id}`);
  }

  createVerifier(data: CreateVerifierRequest): Observable<AdminVerifierSummaryDto> {
    return this.api.post<AdminVerifierSummaryDto>('admin/verifiers', data);
  }

  updateVerifier(id: string, data: UpdateVerifierRequest): Observable<AdminVerifierSummaryDto> {
    return this.api.put<AdminVerifierSummaryDto>(`admin/verifiers/${id}`, data);
  }

  deactivateVerifier(id: string, reason?: string): Observable<any> {
    return this.api.post(`admin/verifiers/${id}/deactivate`, { reason });
  }

  reactivateVerifier(id: string): Observable<any> {
    return this.api.post(`admin/verifiers/${id}/reactivate`, {});
  }

  suspendVerifier(id: string, reason: string): Observable<any> {
    return this.api.post(`admin/verifiers/${id}/suspend`, { reason });
  }

  resetVerifierPassword(id: string, newPassword: string, mustChangePassword = true): Observable<any> {
    return this.api.post(`admin/verifiers/${id}/reset-password`, { newPassword, mustChangePassword });
  }

  deleteVerifier(id: string): Observable<any> {
    return this.api.delete(`admin/verifiers/${id}`);
  }

  private handleAuthSuccess(res: AuthResponseDto): void {
    localStorage.setItem(this.TOKEN_KEY, res.accessToken);
    if (res.refreshToken) {
      localStorage.setItem(this.REFRESH_TOKEN_KEY, res.refreshToken);
    } else {
      localStorage.removeItem(this.REFRESH_TOKEN_KEY);
    }
    const user: UserDto = {
      id: res.userId,
      email: res.email,
      firstName: res.fullName.split(' ')[0] || '',
      lastName: res.fullName.split(' ').slice(1).join(' ') || '',
      fullName: res.fullName,
      companyName: res.organizationName,
      organizationName: res.organizationName,
      currentOrganizationId: res.organizationId,
      role: res.role,
      permissions: res.permissions,
      mustChangePassword: res.mustChangePassword
    };
    localStorage.setItem(this.USER_KEY, JSON.stringify(user));
    this.token.set(res.accessToken);
    this.currentUser.set(user);
    if (res.organizationId) {
      this.currentBusinessId.set(res.organizationId);
    }
  }

  private clearLocalSession(): void {
    localStorage.removeItem(this.TOKEN_KEY);
    localStorage.removeItem(this.REFRESH_TOKEN_KEY);
    localStorage.removeItem(this.USER_KEY);
    localStorage.removeItem('veripass_business_profile');
    this.token.set(null);
    this.currentUser.set(null);
    this.currentBusinessId.set('');
  }

  private getStoredAccessToken(): string | null {
    const token = localStorage.getItem(this.TOKEN_KEY);
    if (token && token.includes('demo_token')) {
      localStorage.removeItem(this.TOKEN_KEY);
      localStorage.removeItem(this.REFRESH_TOKEN_KEY);
      localStorage.removeItem(this.USER_KEY);
      return null;
    }
    return token;
  }

  private getStoredUser(): UserDto | null {
    const data = localStorage.getItem(this.USER_KEY);
    if (!data) return null;
    try {
      const user = JSON.parse(data);
      if (user && (user.email === 'buyer@veripass.in' || user.email === 'supplier@veripass.in' || user.id?.startsWith('a1111111') || user.id?.startsWith('99999999') || user.companyName === 'Tata Industries Pvt Ltd')) {
        localStorage.removeItem(this.USER_KEY);
        localStorage.removeItem(this.TOKEN_KEY);
        localStorage.removeItem(this.REFRESH_TOKEN_KEY);
        return null;
      }
      return user;
    } catch {
      return null;
    }
  }
}
