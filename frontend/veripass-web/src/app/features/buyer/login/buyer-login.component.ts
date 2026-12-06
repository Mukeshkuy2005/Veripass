import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { getUserFriendlyApiError } from '../../../core/services/api-error.util';

@Component({
  selector: 'app-buyer-login',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule],
  templateUrl: './buyer-login.component.html',
  styleUrl: './buyer-login.component.css'
})
export class BuyerLoginComponent {
  private router = inject(Router);
  private auth = inject(AuthService);

  email = '';
  password = '';
  rememberMe = true;
  loading = signal(false);
  showPassword = signal(false);
  errorMessage = signal<string | null>(null);
  mfaRequired = signal(false);
  mfaTicket?: string;
  mfaCode = '';

  togglePassword(): void {
    this.showPassword.update(v => !v);
  }

  onSubmit(): void {
    if (!this.email || !this.password) return;
    this.loading.set(true);
    this.errorMessage.set(null);

    this.auth.login({
      email: this.email.trim(),
      password: this.password
    }).subscribe({
      next: (res) => {
        this.loading.set(false);
        if (res.requiresMfa) {
          this.mfaRequired.set(true);
          this.mfaTicket = res.mfaTicket;
          return;
        }
        if (res.mustChangePassword) {
          this.router.navigate(['/auth/change-password']);
          return;
        }
        this.router.navigate(['/buyer/dashboard']);
      },
      error: (err) => {
        this.loading.set(false);
        this.errorMessage.set(getUserFriendlyApiError(err, {
          statusMessages: { 401: 'Invalid email or password.' },
          fallback: 'Invalid email or password.'
        }));
      }
    });
  }

  verifyMfaCode(): void {
    if (!this.mfaCode.trim() || !this.mfaTicket) return;
    this.loading.set(true);
    this.errorMessage.set(null);

    this.auth.verifyMfaLogin({
      email: this.email.trim(),
      code: this.mfaCode.trim(),
      ticket: this.mfaTicket
    }).subscribe({
      next: (res) => {
        this.loading.set(false);
        if (res.mustChangePassword) {
          this.router.navigate(['/auth/change-password']);
          return;
        }
        this.router.navigate(['/buyer/dashboard']);
      },
      error: (err) => {
        this.loading.set(false);
        this.errorMessage.set(getUserFriendlyApiError(err, {
          statusMessages: { 401: 'Invalid or expired verification code.' },
          fallback: 'Invalid or expired verification code.'
        }));
      }
    });
  }
}
