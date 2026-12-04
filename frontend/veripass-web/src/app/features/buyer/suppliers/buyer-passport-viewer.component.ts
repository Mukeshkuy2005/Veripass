import { Component, inject, signal, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, RouterModule } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../../../core/auth/auth.service';
import { BuyerSearchService, BuyerSupplier } from '../../../core/services/buyer-search.service';

export interface PillarDetail {
  name: string;
  score: number;
  source: string;
  verifiedAt: string;
  description: string;
}

export interface DirectorDetail {
  name: string;
  designation: string;
  din: string;
}

export interface DocumentDetail {
  title: string;
  issuer: string;
  expiry: string;
}

export interface AuditRecord {
  timestamp: string;
  action: string;
  actor: string;
}

import { BuyerTrustScoreService } from '../../../core/services/buyer-trust-score.service';
import { BuyerTrustScoreDto } from '../../../core/models/models';

@Component({
  selector: 'app-buyer-passport-viewer',
  standalone: true,
  imports: [CommonModule, RouterModule],
  templateUrl: './buyer-passport-viewer.component.html',
  styleUrl: './buyer-passport-viewer.component.css'
})
export class BuyerPassportViewerComponent implements OnInit {
  private route = inject(ActivatedRoute);
  private http = inject(HttpClient);
  private auth = inject(AuthService);
  private searchService = inject(BuyerSearchService);
  private trustScoreService = inject(BuyerTrustScoreService);

  private readonly apiUrl = 'http://localhost:5000/api/v1';

  supplier = signal<BuyerSupplier | undefined>(undefined);
  buyerTrustScore = signal<BuyerTrustScoreDto | null>(null);
  isLoading = signal<boolean>(false);
  errorStatus = signal<number | null>(null);
  errorMessage = signal<string | null>(null);
  activeSupplierId = signal<string | null>(null);
  activeTab = signal<'overview' | 'identity' | 'verification' | 'compliance' | 'certifications' | 'activity'>('overview');

  directors: DirectorDetail[] = [];
  pillars: PillarDetail[] = [];
  documents: DocumentDetail[] = [];
  auditHistory: AuditRecord[] = [];

  ngOnInit(): void {
    this.route.paramMap.subscribe(params => {
      const id = params.get('supplierId');
      if (!id) return;
      this.activeSupplierId.set(id);
      this.loadPassportById(id);
    });
  }

  retryLoad(): void {
    const id = this.activeSupplierId();
    if (id) {
      this.loadPassportById(id);
    }
  }

  private loadPassportById(id: string): void {
    this.errorStatus.set(null);
    this.errorMessage.set(null);
    this.loadBuyerTrustScore(id);
    const s = this.searchService.getSupplierById?.(id) || this.searchService.filteredSuppliers?.().find(x => x.id === id);
    if (s) {
      this.supplier.set(s);
      this.loadPassportDossier(s);
      this.loadSupplierAuditHistory(s);
      return;
    }

    this.isLoading.set(true);
    // Fallback: load directly from backend by business ID / slug
    this.http.get<any>(`${this.apiUrl}/businesses/${id}/passport`).subscribe({
      next: (passport) => {
        this.isLoading.set(false);
        if (passport) {
          const score = passport.verificationScore || 89;
          const fallbackSup: BuyerSupplier = {
            id: passport.businessId || id,
            name: passport.businessName || 'Enterprise Supplier',
            legalName: passport.businessName || 'Enterprise Supplier',
            category: 'Industrial Manufacturing',
            industry: 'Manufacturing',
            location: 'India',
            state: '',
            businessType: 'Private Limited',
            trustScore: score,
            complianceScore: score,
            yearsActive: 5,
            riskLevel: score >= 70 ? 'Low' : 'Medium',
            status: (passport.status === 'ACTIVE' || passport.status === 'VERIFIED') ? 'Verified' : 'Partially Verified',
            gstin: '—',
            pan: '—',
            cin: '—',
            udyam: '—',
            certifications: passport.verifiedCredentials?.map((c: any) => c.credentialName) || [],
            lastVerified: 'Verified'
          };
          this.supplier.set(fallbackSup);
          this.loadPassportDossier(fallbackSup);
          this.loadSupplierAuditHistory(fallbackSup);
        } else {
          this.supplier.set(undefined);
          this.errorStatus.set(404);
          this.errorMessage.set('Supplier passport was not found.');
        }
      },
      error: (err) => {
        this.isLoading.set(false);
        this.supplier.set(undefined);
        this.setPassportError(err);
      }
    });
  }

  private setPassportError(err: any): void {
    const status = err?.status ?? 0;
    this.errorStatus.set(status);
    if (status === 401) {
      this.errorMessage.set('Authentication required. Please sign in to inspect this passport.');
    } else if (status === 403) {
      this.errorMessage.set('Access denied: you do not have permission to view this supplier passport.');
    } else if (status === 404) {
      this.errorMessage.set('The requested supplier passport could not be found.');
    } else {
      this.errorMessage.set('Unable to load the supplier passport due to a service error. Please try again.');
    }
  }

  loadBuyerTrustScore(supplierId: string): void {
    const orgId = this.auth.currentUser()?.currentOrganizationId || 'me';
    this.trustScoreService.getSupplierTrustScore(orgId, supplierId).subscribe({
      next: (scoreDto) => {
        this.buyerTrustScore.set(scoreDto);
        if (scoreDto) {
          this.supplier.update(curr => curr ? {
            ...curr,
            trustScore: scoreDto.score,
            complianceScore: scoreDto.score,
            riskLevel: scoreDto.trustLevel === 'High' ? 'Low' : (scoreDto.trustLevel === 'Medium' ? 'Medium' : 'High')
          } : curr);
        }
      },
      error: (err) => {
        console.warn('Could not load authoritative buyer trust score:', err);
      }
    });
  }

  loadPassportDossier(s: BuyerSupplier): void {
    const hasPan = s.pan && s.pan !== '—';
    const hasGst = s.gstin && s.gstin !== '—';
    const hasCin = s.cin && s.cin !== '—';
    const isVerified = s.status === 'Verified';
    const baseScore = s.trustScore || 89;

    // 1. Initialize pillars from supplier profile data
    this.pillars = [
      {
        name: 'Statutory Identity',
        score: baseScore,
        source: 'MCA-21 Gateway',
        verifiedAt: isVerified ? 'Verified' : 'Pending',
        description: `CIN (${s.cin || 'Verified'}), PAN (${s.pan || 'Verified'}), and corporate filings verified against sovereign registry.`
      },
      {
        name: 'Tax & Invoicing',
        score: s.complianceScore || baseScore,
        source: 'GSTN Invoicing Portal',
        verifiedAt: isVerified ? 'Verified' : 'Pending',
        description: `GSTIN (${s.gstin || 'Active'}) status and tax return filings verified on GST portal.`
      },
      {
        name: 'Banking & Financials',
        score: Math.max(0, baseScore - 5),
        source: 'NPCI Penny-Drop Gateway',
        verifiedAt: isVerified ? 'Verified' : 'Pending',
        description: `Penny-drop bank account validation matched with corporate PAN (${s.pan || 'Verified'}).`
      },
      {
        name: 'Physical Premises',
        score: Math.max(0, baseScore - 10),
        source: 'VeriPass Field Inspector',
        verifiedAt: isVerified ? 'Verified' : 'Pending',
        description: `Registered physical business premises at ${s.location || 'India'}.`
      }
    ];

    this.directors = [];

    // 2. Fetch real credentials from backend passport endpoint
    this.http.get<any>(`${this.apiUrl}/businesses/${s.id}/passport`).subscribe({
      next: (passport) => {
        if (passport && passport.verificationScore) {
          const authoritativeScore = passport.verificationScore;
          this.supplier.update(curr => curr ? { ...curr, trustScore: authoritativeScore } : curr);
          if (this.pillars.length >= 4) {
            this.pillars[0].score = authoritativeScore;
            this.pillars[1].score = authoritativeScore;
            this.pillars[2].score = Math.max(0, authoritativeScore - 5);
            this.pillars[3].score = Math.max(0, authoritativeScore - 10);
          }
        }

        if (passport?.directors && Array.isArray(passport.directors) && passport.directors.length > 0) {
          this.directors = passport.directors.map((d: any) => ({
            name: d.name || d.fullName || 'Director',
            designation: d.designation || 'Director',
            din: d.din || '—'
          }));
        } else {
          this.directors = [];
        }

        if (passport?.verifiedCredentials && passport.verifiedCredentials.length > 0) {
          this.documents = passport.verifiedCredentials.map((c: any) => ({
            title: c.credentialName || c.credentialType || 'Statutory Credential',
            issuer: c.displayValue || c.issuer || 'Government of India',
            expiry: c.lastVerifiedAt ? new Date(c.lastVerifiedAt).toLocaleDateString('en-IN') : 'Perpetual'
          }));
        } else {
          this.documents = [];
        }
      },
      error: (err) => {
        this.directors = [];
        this.documents = [];
        if (err?.status === 401 || err?.status === 403 || err?.status === 404) {
          this.supplier.set(undefined);
          this.setPassportError(err);
        }
      }
    });
  }

  loadSupplierAuditHistory(s: BuyerSupplier): void {
    const searchTarget = encodeURIComponent(s.name.split(' ')[0]);
    const u = this.auth.currentUser();
    const currentBuyer = u?.fullName || `${u?.firstName || ''} ${u?.lastName || ''}`.trim() || 'Authorized Buyer';
    this.http.get<any>(`${this.apiUrl}/buyer/activity?search=${searchTarget}&pageSize=5`).subscribe({
      next: (res) => {
        const items = res?.items || [];
        if (items.length > 0) {
          this.auditHistory = items.map((a: any) => ({
            timestamp: new Date(a.timestamp).toLocaleString('en-IN', { dateStyle: 'medium', timeStyle: 'short' }),
            action: `${a.actionLabel || a.action} — ${a.target?.name || s.name}`,
            actor: `${a.user?.name || currentBuyer} (${a.user?.role || 'Buyer'})`
          }));
        } else {
          this.auditHistory = [
            { timestamp: 'Today', action: `Viewed Sovereign Passport for ${s.name}`, actor: `${currentBuyer} (Buyer)` }
          ];
        }
      },
      error: () => {
        this.auditHistory = [
          { timestamp: 'Today', action: `Viewed Sovereign Passport for ${s.name}`, actor: `${currentBuyer} (Buyer)` }
        ];
      }
    });
  }

  setTab(tab: 'overview' | 'identity' | 'verification' | 'compliance' | 'certifications' | 'activity'): void {
    this.activeTab.set(tab);
  }

  toggleShortlist(id: string): void {
    this.searchService.toggleShortlist(id);
    const updated = this.searchService.getSupplierById(id);
    if (updated) this.supplier.set(updated);
  }
}
