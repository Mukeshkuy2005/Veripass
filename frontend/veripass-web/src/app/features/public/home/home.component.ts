import { Component, HostListener, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Meta, Title } from '@angular/platform-browser';
import { Router, RouterModule } from '@angular/router';
import { VpSectionHeaderComponent } from '../../../shared/components/vp-section-header/vp-section-header.component';

interface PassportCredentialPreview {
  label: string;
  authority: string;
  evidenceNote: string;
}

interface PassportPreviewSample {
  tabLabel: string;
  passportId: string;
  legalName: string;
  industry: string;
  location: string;
  badgeText: string;
  score: number;
  riskLabel: string;
  lastVerified: string;
  credentials: PassportCredentialPreview[];
}

interface FeatureItem {
  id: string;
  title: string;
  description: string;
  benefit: string;
  showcaseTab: ShowcaseTab;
  actionLabel: string;
}

interface WorkflowStep {
  num: string;
  id: 'register' | 'submit' | 'verify' | 'share';
  title: string;
  description: string;
}

interface ShareScopeOption {
  key: 'identity' | 'gst' | 'pan' | 'bank' | 'certifications';
  label: string;
}

interface SecurityPillar {
  id: 'scope' | 'masked' | 'integrity' | 'audit';
  title: string;
  description: string;
}

interface AudienceCard {
  id: 'suppliers' | 'buyers' | 'compliance';
  role: string;
  title: string;
  description: string;
  points: string[];
  ctaLabel: string;
  route: string;
}

interface FaqItem {
  id: number;
  question: string;
  answer: string;
}

interface BuyerSampleSupplier {
  passportId: string;
  name: string;
  meta: string;
  score: number;
  riskBadge: string;
  scoreClass: 'score-high' | 'score-mid';
  breakdown: {
    identity: string;
    credentials: string;
    compliance: string;
    verification: string;
  };
}

type ShowcaseTab = 'supplier' | 'buyer' | 'compliance';
type CompliancePreviewState = 'valid' | 'warning';

@Component({
  selector: 'app-home',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, VpSectionHeaderComponent],
  templateUrl: './home.component.html',
  styleUrl: './home.component.css'
})
export class HomeComponent implements OnInit {
  private router = inject(Router);
  private titleService = inject(Title);
  private metaService = inject(Meta);

  quickLookupQuery = '';
  lookupError = signal<string | null>(null);
  activeSampleIndex = signal(0);
  selectedCredIndex = signal(0);
  selectedFeatureId = signal<string>('passport');
  activeShowcaseTab = signal<ShowcaseTab>('supplier');
  selectedBuyerRowId = signal<string>('VP-IN-2026-92644');
  shortlistedIds = signal<string[]>(['VP-IN-2026-92644']);
  compliancePreviewState = signal<CompliancePreviewState>('valid');
  openFaqId = signal<number | null>(1);
  showBackToTop = signal(false);

  shareScope = signal<Record<ShareScopeOption['key'], boolean>>({
    identity: true,
    gst: true,
    pan: false,
    bank: false,
    certifications: true
  });

  readonly statutoryRails = ['GSTN', 'CBDT PAN (NSDL)', 'MCA21', 'MSME Udyam', 'NPCI Penny Drop'];

  readonly legacyProblems = [
    'Suppliers email GST, PAN, MCA CIN, Udyam, bank proof, and ISO files separately to each new buyer.',
    'Procurement teams cross-check portals by hand, increasing review effort and room for discrepancies.',
    'Point-in-time checks miss expired certificates, suspended GSTINs, or changed bank details after onboarding.',
    'Evaluation criteria vary across teams without a consistent, auditable compliance score.'
  ];

  readonly veripassSolutions = [
    'Verify GSTIN, PAN, MCA21, Udyam, bank, and quality certificates in one supplier workspace.',
    'Share a Business Passport via link or QR code while controlling which credential fields buyers see.',
    'Background compliance jobs flag credentials expiring within 30 days and re-verify records every 90 days.',
    'Compare vendors using a deterministic 0–100 Trust Score tailored to buyer verification rules.'
  ];

  readonly passportSamples: PassportPreviewSample[] = [
    {
      tabLabel: 'ABC Industrial (88)',
      passportId: 'VP-IN-2026-92644',
      legalName: 'ABC INDUSTRIAL DYNAMICS',
      industry: 'Precision Engineering & Tooling',
      location: 'Mumbai, Maharashtra',
      badgeText: 'Sample Preview',
      score: 88,
      riskLabel: 'Low Risk',
      lastVerified: '07 Oct 2026',
      credentials: [
        {
          label: 'GSTN',
          authority: 'Active Regular',
          evidenceNote: 'GSTN check: Active Regular taxpayer status & filing history verified.'
        },
        {
          label: 'CBDT PAN',
          authority: 'Matched',
          evidenceNote: 'NSDL / CBDT check: PAN validity and legal entity name matched.'
        },
        {
          label: 'MCA21 / Addr',
          authority: 'Verified',
          evidenceNote: 'MCA21 & premises check: Corporate registration and address verified.'
        },
        {
          label: 'NPCI Bank',
          authority: 'Penny-Drop OK',
          evidenceNote: 'NPCI penny-drop: Beneficiary account name matched against legal entity.'
        }
      ]
    },
    {
      tabLabel: 'Axionis Mfg (82)',
      passportId: 'VP-IN-2026-46190',
      legalName: 'Axionis Manufacturing Pvt. Ltd.',
      industry: 'IT & Electronic Systems',
      location: 'Bengaluru, Karnataka',
      badgeText: 'Sample Preview',
      score: 82,
      riskLabel: 'Verified',
      lastVerified: '07 Oct 2026',
      credentials: [
        {
          label: 'GSTN',
          authority: 'Active Regular',
          evidenceNote: 'GSTN check: Active Regular registration confirmed.'
        },
        {
          label: 'CBDT PAN',
          authority: 'Matched',
          evidenceNote: 'NSDL / CBDT check: PAN status and entity category verified.'
        },
        {
          label: 'MSME Udyam',
          authority: 'Verified',
          evidenceNote: 'Udyam check: MSME enterprise classification and NIC code validated.'
        },
        {
          label: 'ISO 9001',
          authority: 'Valid 2027',
          evidenceNote: 'ISO 9001 certificate parsed via OCR with expiry tracked.'
        }
      ]
    }
  ];

  readonly features: FeatureItem[] = [
    {
      id: 'passport',
      title: 'Portable Business Passport & QR',
      description: 'Package verified legal identity, tax registrations, and certificates into one shareable dossier with a unique Passport ID and QR code.',
      benefit: 'Eliminate repetitive document uploads across buyers.',
      showcaseTab: 'supplier',
      actionLabel: 'Preview passport sharing'
    },
    {
      id: 'adapters',
      title: 'Indian Statutory Registry Adapters',
      description: 'Cross-check business identifiers across GSTN, CBDT PAN (NSDL), MCA21, MSME Udyam, and NPCI bank penny-drop adapters.',
      benefit: 'Replace manual portal lookups with structured evidence.',
      showcaseTab: 'compliance',
      actionLabel: 'See verification flow'
    },
    {
      id: 'ocr',
      title: 'Document OCR & SHA-256 Vault',
      description: 'Parse Indian statutory formats (GST REG-06, PAN, Udyam, cheques, ISO) with layout and tamper-check analysis plus SHA-256 hashing.',
      benefit: 'Catch altered files and verify document integrity.',
      showcaseTab: 'compliance',
      actionLabel: 'Inspect document vault'
    },
    {
      id: 'score',
      title: 'Deterministic 0–100 Trust Score',
      description: 'Compute a transparent score across Identity (25%), Credentials (25%), Compliance (20%), Verification (20%), and Risk Deductions.',
      benefit: 'Evaluate vendors with consistent, explainable criteria.',
      showcaseTab: 'buyer',
      actionLabel: 'Explore Trust Score matrix'
    },
    {
      id: 'monitoring',
      title: 'Automated Expiry & Re-Checks',
      description: 'Background compliance workers detect credentials within 30 days of expiry and re-verify active records on a 90-day cycle.',
      benefit: 'Spot lapsed certificates before compliance gaps occur.',
      showcaseTab: 'compliance',
      actionLabel: 'Preview monitoring states'
    },
    {
      id: 'buyer-tools',
      title: 'Supplier Discovery & Onboarding',
      description: 'Buyers search verified suppliers, compare Trust Scores side by side, manage shortlists, and track structured onboarding requests.',
      benefit: 'Keep procurement evaluations and approvals in one workspace.',
      showcaseTab: 'buyer',
      actionLabel: 'Open buyer preview'
    }
  ];

  readonly workflowSteps: WorkflowStep[] = [
    {
      num: '01',
      id: 'register',
      title: 'Register Organization',
      description: 'Create your supplier workspace with legal name, entity type, registered address, and primary industry.'
    },
    {
      num: '02',
      id: 'submit',
      title: 'Submit Credentials',
      description: 'Upload GST, PAN, MCA CIN, Udyam, bank proof, and ISO certificates—stored with SHA-256 hashes.'
    },
    {
      num: '03',
      id: 'verify',
      title: 'Verify & Score',
      description: 'OCR parsing, registry adapters, compliance rules, and assigned verifiers validate evidence and compute your score.'
    },
    {
      num: '04',
      id: 'share',
      title: 'Share & Monitor',
      description: 'Publish your QR-enabled Business Passport with scoped field visibility while workers monitor expiries.'
    }
  ];

  readonly shareScopeOptions: ShareScopeOption[] = [
    { key: 'identity', label: 'Identity' },
    { key: 'gst', label: 'GSTN' },
    { key: 'pan', label: 'PAN' },
    { key: 'bank', label: 'Bank' },
    { key: 'certifications', label: 'ISO Certs' }
  ];

  readonly buyerSampleSuppliers: BuyerSampleSupplier[] = [
    {
      passportId: 'VP-IN-2026-92644',
      name: 'ABC INDUSTRIAL DYNAMICS',
      meta: 'Precision Engineering • Mumbai • GSTN, PAN, Bank',
      score: 88,
      riskBadge: 'Low Risk',
      scoreClass: 'score-high',
      breakdown: {
        identity: '23 / 25',
        credentials: '22 / 25',
        compliance: '18 / 20',
        verification: '25 / 30 (incl. 0 risk deductions)'
      }
    },
    {
      passportId: 'VP-IN-2026-46190',
      name: 'Axionis Manufacturing Pvt. Ltd.',
      meta: 'IT & Electronic Systems • Bengaluru • GSTN, PAN, Udyam',
      score: 82,
      riskBadge: 'Verified',
      scoreClass: 'score-mid',
      breakdown: {
        identity: '22 / 25',
        credentials: '20 / 25',
        compliance: '17 / 20',
        verification: '23 / 30 (0 risk deductions)'
      }
    }
  ];

  readonly securityPillars: SecurityPillar[] = [
    {
      id: 'scope',
      title: 'Field-Level Passport Sharing',
      description: 'Each share link stores an access-scope configuration (Identity, GST, PAN, Bank, Certifications). Public endpoints omit unshared fields from the response.'
    },
    {
      id: 'masked',
      title: 'Masked Financial & Tax Identifiers',
      description: 'Bank account displays expose only the last four digits, and PAN values are masked where full numbers are not required.'
    },
    {
      id: 'integrity',
      title: 'Integrity Hashing & Role-Based Access',
      description: 'Uploaded files are hashed with SHA-256 on ingestion. Sessions use HMAC-SHA256 JWT tokens, BCrypt passwords, SHA-256 refresh tokens, and permission-based RBAC.'
    },
    {
      id: 'audit',
      title: 'Immutable Audit Logging',
      description: 'State changes, document uploads, verification approvals, and passport shares write immutable rows to audit logs with actor, organization, and correlation IDs.'
    }
  ];

  readonly targetAudiences: AudienceCard[] = [
    {
      id: 'suppliers',
      role: 'Suppliers & Manufacturers',
      title: 'Prove compliance once and share everywhere',
      description: 'Centralize GST, PAN, MCA, Udyam, bank proof, and ISO certificates in a single passport instead of filling out repetitive buyer onboarding forms.',
      points: [
        'Maintain one verified statutory profile',
        'Track 30-day renewal notices on your calendar',
        'Control field-level access per buyer share'
      ],
      ctaLabel: 'Create Supplier Passport',
      route: '/auth/register-supplier'
    },
    {
      id: 'buyers',
      role: 'Enterprise Procurement Teams',
      title: 'Standardize vendor evaluation & onboarding',
      description: 'Discover verified Indian suppliers, compare 0–100 Trust Scores against custom organization rules, manage shortlists, and track onboarding approvals.',
      points: [
        'Compare vendors side by side with clear scores',
        'Enforce custom buyer verification profiles',
        'Track onboarding requests to approval'
      ],
      ctaLabel: 'Open Buyer Workspace',
      route: '/auth/register-buyer'
    },
    {
      id: 'compliance',
      role: 'Compliance & Verification Teams',
      title: 'Review evidence with clear audit trails',
      description: 'Examine OCR-extracted fields against statutory adapter checks, resolve escalated cases and disputes, and monitor 30-day expiry alerts.',
      points: [
        'Inspect structured OCR and registry outputs',
        'Manage verification queues and disputes',
        'Audit every approval and state change'
      ],
      ctaLabel: 'Verify a Business',
      route: '/verify'
    }
  ];

  readonly faqs: FaqItem[] = [
    {
      id: 1,
      question: 'What is a VeriPass Business Passport?',
      answer: 'A Business Passport is a centralized digital profile for an Indian business. It brings together verified legal identity, statutory registrations (GSTIN, PAN, MCA CIN, Udyam), bank verification, and compliance status with a 0–100 Trust Score that can be shared with buyers via link or QR code.'
    },
    {
      id: 2,
      question: 'Which Indian business credentials does VeriPass support?',
      answer: 'VeriPass supports GSTIN (GSTN), Permanent Account Number (CBDT / NSDL), MCA Certificate of Incorporation (MCA21), MSME Udyam registration, bank account beneficiary matching (NPCI penny-drop), registered address proofs, and quality certifications such as ISO 9001.'
    },
    {
      id: 3,
      question: 'How is the 0–100 Trust Score calculated?',
      answer: 'The Trust Score is deterministic and weighted across five pillars: Identity (25%), Credentials (25%), Compliance (20%), Verification (20%), minus any Risk Deductions from unresolved tamper warnings, mismatches, or open disputes. Every calculation is recorded as a snapshot.'
    },
    {
      id: 4,
      question: 'Can suppliers control which details buyers see?',
      answer: 'Yes. Suppliers configure field-level access scopes (Identity, GST, PAN, Bank, and Certifications) when generating share links, and sensitive fields like PAN and bank account numbers are masked in standard views.'
    },
    {
      id: 5,
      question: 'What happens when a document approaches expiry or is flagged?',
      answer: 'Background compliance workers inspect credential expiry dates on a 30-day window to issue renewal alerts and run periodic 90-day re-verification checks. Expired or flagged records create compliance events, log risk signals, and recalculate affected Trust Scores.'
    },
    {
      id: 6,
      question: 'How do buyers and suppliers get started?',
      answer: 'Suppliers register a Business (Supplier) workspace to upload credentials and publish their Business Passport. Enterprise procurement teams register a Buyer workspace to search suppliers, compare Trust Scores, and manage onboarding requests.'
    }
  ];

  activePassport = computed(() => this.passportSamples[this.activeSampleIndex()] ?? this.passportSamples[0]);

  activeCredentialDetail = computed(() => {
    const creds = this.activePassport().credentials;
    return creds[this.selectedCredIndex()] ?? creds[0];
  });

  selectedFeature = computed(() => {
    return this.features.find(f => f.id === this.selectedFeatureId()) ?? this.features[0];
  });

  sharedFieldSummary = computed(() => {
    const scope = this.shareScope();
    const shared = this.shareScopeOptions.filter(opt => scope[opt.key]).map(opt => opt.label);
    return {
      count: shared.length,
      total: this.shareScopeOptions.length,
      text: shared.length > 0 ? shared.join(', ') : 'None selected'
    };
  });

  selectedBuyerSupplier = computed(() => {
    return (
      this.buyerSampleSuppliers.find(s => s.passportId === this.selectedBuyerRowId()) ??
      this.buyerSampleSuppliers[0]
    );
  });

  ngOnInit(): void {
    this.titleService.setTitle("VERIPASS — India's Business Compliance & Vendor Identity Network");
    this.metaService.updateTag({
      name: 'description',
      content: 'Verify GSTIN, PAN, MCA21, MSME Udyam, and NPCI bank credentials once. Share a structured Business Passport with a deterministic 0–100 Trust Score and automated expiry monitoring.'
    });
  }

  @HostListener('window:scroll')
  onWindowScroll(): void {
    this.showBackToTop.set(window.scrollY > 520);
  }

  selectSample(index: number): void {
    this.activeSampleIndex.set(index);
    this.selectedCredIndex.set(0);
  }

  onSampleTabKeydown(event: KeyboardEvent, currentIndex: number): void {
    const count = this.passportSamples.length;
    if (event.key === 'ArrowRight') {
      event.preventDefault();
      this.selectSample((currentIndex + 1) % count);
    } else if (event.key === 'ArrowLeft') {
      event.preventDefault();
      this.selectSample((currentIndex - 1 + count) % count);
    } else if (event.key === 'Home') {
      event.preventDefault();
      this.selectSample(0);
    } else if (event.key === 'End') {
      event.preventDefault();
      this.selectSample(count - 1);
    }
  }

  selectCredential(index: number): void {
    this.selectedCredIndex.set(index);
  }

  selectFeature(feature: FeatureItem): void {
    this.selectedFeatureId.set(feature.id);
  }

  jumpToFeatureShowcase(feature: FeatureItem): void {
    this.selectedFeatureId.set(feature.id);
    this.activeShowcaseTab.set(feature.showcaseTab);
    document.getElementById('showcase')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  selectShowcaseTab(tab: ShowcaseTab): void {
    this.activeShowcaseTab.set(tab);
  }

  onShowcaseTabKeydown(event: KeyboardEvent, currentTab: ShowcaseTab): void {
    const tabs: ShowcaseTab[] = ['supplier', 'buyer', 'compliance'];
    const idx = tabs.indexOf(currentTab);
    if (event.key === 'ArrowRight') {
      event.preventDefault();
      this.selectShowcaseTab(tabs[(idx + 1) % tabs.length]);
    } else if (event.key === 'ArrowLeft') {
      event.preventDefault();
      this.selectShowcaseTab(tabs[(idx - 1 + tabs.length) % tabs.length]);
    } else if (event.key === 'Home') {
      event.preventDefault();
      this.selectShowcaseTab(tabs[0]);
    } else if (event.key === 'End') {
      event.preventDefault();
      this.selectShowcaseTab(tabs[tabs.length - 1]);
    }
  }

  toggleShareField(key: ShareScopeOption['key']): void {
    this.shareScope.update(scope => ({ ...scope, [key]: !scope[key] }));
  }

  selectBuyerRow(passportId: string): void {
    this.selectedBuyerRowId.set(passportId);
  }

  toggleShortlist(passportId: string, event: Event): void {
    event.stopPropagation();
    this.shortlistedIds.update(ids =>
      ids.includes(passportId) ? ids.filter(id => id !== passportId) : [...ids, passportId]
    );
  }

  isShortlisted(passportId: string): boolean {
    return this.shortlistedIds().includes(passportId);
  }

  setCompliancePreviewState(state: CompliancePreviewState): void {
    this.compliancePreviewState.set(state);
  }

  toggleFaq(id: number): void {
    this.openFaqId.update(curr => (curr === id ? null : id));
  }

  fillSampleLookup(passportId: string): void {
    this.quickLookupQuery = passportId;
    this.lookupError.set(null);
  }

  submitQuickLookup(): void {
    const query = this.quickLookupQuery.trim();
    if (!query) {
      this.lookupError.set('Enter a Passport ID or GSTIN, or choose a sample ID below.');
      return;
    }
    this.lookupError.set(null);
    this.router.navigate(['/verify'], { queryParams: { id: query } });
  }

  scrollToTop(): void {
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }
}
