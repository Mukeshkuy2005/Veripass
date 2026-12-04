import { Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { VpBrandMarkComponent } from '../vp-brand-mark/vp-brand-mark.component';

@Component({
  selector: 'app-vp-footer',
  standalone: true,
  imports: [CommonModule, RouterModule, VpBrandMarkComponent],
  templateUrl: './vp-footer.component.html',
  styleUrl: './vp-footer.component.css'
})
export class VpFooterComponent {}
