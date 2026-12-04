import { Component, Input } from '@angular/core';

@Component({
  selector: 'app-vp-brand-mark',
  standalone: true,
  template: `
    <svg
      viewBox="0 0 24 24"
      fill="none"
      [attr.width]="sizePx"
      [attr.height]="sizePx"
      class="vp-shield-svg"
      aria-hidden="true"
    >
      <path d="M12 2L4 6V11.5C4 16.5 7.4 21.1 12 22C16.6 21.1 20 16.5 20 11.5V6L12 2Z" fill="#2563EB" stroke="#1D4ED8" stroke-width="1.5"/>
      <path d="M9 11.5L11 13.5L15.5 9" stroke="#FFFFFF" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
    </svg>
  `,
  styles: [`
    :host {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }
    .vp-shield-svg {
      display: block;
    }
  `]
})
export class VpBrandMarkComponent {
  @Input() sizePx = 34;
}

