import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';

@Component({
  selector: 'app-vp-section-header',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div class="vp-section-header" [class.align-left]="align === 'left'">
      @if (eyebrow) {
        <span class="vp-section-eyebrow">{{ eyebrow }}</span>
      }
      <h2 class="vp-section-title">{{ title }}</h2>
      @if (subtitle) {
        <p class="vp-section-subtitle">{{ subtitle }}</p>
      }
    </div>
  `,
  styles: [`
    .vp-section-header {
      text-align: center;
      max-width: 680px;
      margin: 0 auto 36px auto;
    }

    .vp-section-header.align-left {
      text-align: left;
      margin-left: 0;
    }

    .vp-section-eyebrow {
      display: inline-block;
      font-size: 11.5px;
      font-weight: 700;
      letter-spacing: 0.09em;
      text-transform: uppercase;
      color: #2563EB;
      margin-bottom: 10px;
    }

    .vp-section-title {
      font-family: 'Outfit', 'Inter', -apple-system, BlinkMacSystemFont, sans-serif;
      font-size: clamp(24px, 5vw, 34px);
      font-weight: 700;
      line-height: 1.18;
      letter-spacing: -0.02em;
      color: #0F172A;
      margin-bottom: 12px;
    }

    .vp-section-subtitle {
      font-size: 16px;
      line-height: 1.6;
      color: #475569;
    }
  `]
})
export class VpSectionHeaderComponent {
  @Input() eyebrow = '';
  @Input({ required: true }) title = '';
  @Input() subtitle = '';
  @Input() align: 'center' | 'left' = 'center';
}

