import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { getUserFriendlyApiError } from '../../../core/services/api-error.util';

@Component({
  selector: 'app-reset-password',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule],
  template: `
    <div style="min-height:100vh;display:flex;align-items:center;justify-content:center;background:#f8fafc;padding:24px;">
      <div style="width:100%;max-width:440px;background:#ffffff;border:1px solid #e2e8f0;border-radius:12px;padding:32px;box-shadow:0 4px 20px rgba(15,23,42,0.06);">
        <h1 style="margin:0 0 8px;font-size:22px;color:#0f172a;">Set a new password</h1>
        <p style="margin:0 0 20px;font-size:14px;color:#475569;">
          Enter your email, the reset token sent to your inbox, and a new password (minimum 8 characters).
        </p>

        <div *ngIf="successMessage()" style="padding:12px 14px;border-radius:8px;background:#ecfdf5;border:1px solid #a7f3d0;color:#065f46;font-size:13px;margin-bottom:16px;">
          {{ successMessage() }}
        </div>
        <div *ngIf="errorMessage()" style="padding:12px;border-radius:8px;background:#fef2f2;border:1px solid #fecaca;color:#b91c1c;font-size:13px;margin-bottom:16px;">
          {{ errorMessage() }}
        </div>

        <form (ngSubmit)="submit()">
          <label style="display:block;font-size:13px;font-weight:600;color:#334155;margin-bottom:6px;">Work Email</label>
          <input type="email" [(ngModel)]="email" name="email" required style="width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #cbd5e1;border-radius:8px;margin-bottom:12px;font-size:14px;" />

          <label style="display:block;font-size:13px;font-weight:600;color:#334155;margin-bottom:6px;">Reset Token</label>
          <input type="text" [(ngModel)]="token" name="token" required style="width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #cbd5e1;border-radius:8px;margin-bottom:12px;font-size:14px;" />

          <label style="display:block;font-size:13px;font-weight:600;color:#334155;margin-bottom:6px;">New Password</label>
          <input type="password" [(ngModel)]="newPassword" name="newPassword" required minlength="8" style="width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #cbd5e1;border-radius:8px;margin-bottom:12px;font-size:14px;" />

          <label style="display:block;font-size:13px;font-weight:600;color:#334155;margin-bottom:6px;">Confirm Password</label>
          <input type="password" [(ngModel)]="confirmPassword" name="confirmPassword" required style="width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #cbd5e1;border-radius:8px;margin-bottom:16px;font-size:14px;" />

          <button
            type="submit"
            [disabled]="loading() || !isFormValid()"
            style="width:100%;padding:11px;border:none;border-radius:8px;background:#1d4ed8;color:#fff;font-weight:600;font-size:14px;cursor:pointer;">
            {{ loading() ? 'Resetting Password...' : 'Reset Password' }}
          </button>
        </form>

        <div style="margin-top:16px;text-align:center;font-size:13px;">
          <a routerLink="/auth/login" style="color:#1d4ed8;text-decoration:none;">&larr; Back to sign in</a>
        </div>
      </div>
    </div>
  `
})
export class ResetPasswordComponent implements OnInit {
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private auth = inject(AuthService);

  email = '';
  token = '';
  newPassword = '';
  confirmPassword = '';
  loading = signal(false);
  successMessage = signal<string | null>(null);
  errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.email = (this.route.snapshot.queryParams['email'] || '').trim();
    this.token = (this.route.snapshot.queryParams['token'] || '').trim();
  }

  isFormValid(): boolean {
    return !!this.email.trim() && !!this.token.trim() && this.newPassword.length >= 8 && this.newPassword === this.confirmPassword;
  }

  submit(): void {
    if (!this.isFormValid()) return;
    this.loading.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    this.auth.resetPassword({
      email: this.email.trim(),
      token: this.token.trim(),
      newPassword: this.newPassword
    }).subscribe({
      next: () => {
        this.loading.set(false);
        this.successMessage.set('Your password has been reset. Redirecting to sign in...');
        setTimeout(() => this.router.navigate(['/auth/login']), 1500);
      },
      error: (err) => {
        this.loading.set(false);
        this.errorMessage.set(getUserFriendlyApiError(err, {
          fallback: 'Invalid or expired password reset token.'
        }));
      }
    });
  }
}

