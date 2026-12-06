import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { getUserFriendlyApiError } from '../../../core/services/api-error.util';

@Component({
  selector: 'app-forgot-password',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule],
  template: `
    <div style="min-height:100vh;display:flex;align-items:center;justify-content:center;background:#f8fafc;padding:24px;">
      <div style="width:100%;max-width:440px;background:#ffffff;border:1px solid #e2e8f0;border-radius:12px;padding:32px;box-shadow:0 4px 20px rgba(15,23,42,0.06);">
        <h1 style="margin:0 0 8px;font-size:22px;color:#0f172a;">Reset your password</h1>
        <p style="margin:0 0 20px;font-size:14px;color:#475569;">
          Enter your registered work email address and we will send a single-use password reset token.
        </p>

        <div *ngIf="submitted()" style="padding:12px 14px;border-radius:8px;background:#ecfdf5;border:1px solid #a7f3d0;color:#065f46;font-size:13px;margin-bottom:16px;">
          If an account exists for <strong>{{ email }}</strong>, a password reset token has been sent to that address.
          <div style="margin-top:8px;">
            <a [routerLink]="['/auth/reset-password']" [queryParams]="{ email: email }" style="color:#1d4ed8;font-weight:600;">Continue with reset token &rarr;</a>
          </div>
        </div>

        <div *ngIf="errorMessage()" style="padding:12px;border-radius:8px;background:#fef2f2;border:1px solid #fecaca;color:#b91c1c;font-size:13px;margin-bottom:16px;">
          {{ errorMessage() }}
        </div>

        <form (ngSubmit)="submit()">
          <label style="display:block;font-size:13px;font-weight:600;color:#334155;margin-bottom:6px;">Work Email</label>
          <input
            type="email"
            [(ngModel)]="email"
            name="email"
            required
            placeholder="name@company.com"
            style="width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #cbd5e1;border-radius:8px;margin-bottom:16px;font-size:14px;" />
          <button
            type="submit"
            [disabled]="loading() || !email.trim()"
            style="width:100%;padding:11px;border:none;border-radius:8px;background:#1d4ed8;color:#fff;font-weight:600;font-size:14px;cursor:pointer;">
            {{ loading() ? 'Sending Request...' : 'Send Reset Token' }}
          </button>
        </form>

        <div style="margin-top:16px;text-align:center;font-size:13px;">
          <a routerLink="/auth/login" style="color:#1d4ed8;text-decoration:none;">&larr; Back to sign in</a>
        </div>
      </div>
    </div>
  `
})
export class ForgotPasswordComponent {
  private auth = inject(AuthService);
  private router = inject(Router);

  email = '';
  loading = signal(false);
  submitted = signal(false);
  errorMessage = signal<string | null>(null);

  submit(): void {
    const cleanEmail = this.email.trim();
    if (!cleanEmail) return;
    this.loading.set(true);
    this.errorMessage.set(null);

    this.auth.forgotPassword(cleanEmail).subscribe({
      next: () => {
        this.loading.set(false);
        this.submitted.set(true);
      },
      error: (err) => {
        this.loading.set(false);
        this.errorMessage.set(getUserFriendlyApiError(err, {
          fallback: 'Unable to process password reset request.'
        }));
      }
    });
  }
}

