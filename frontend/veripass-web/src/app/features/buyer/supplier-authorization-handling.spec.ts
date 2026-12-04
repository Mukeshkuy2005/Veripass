import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { signal } from '@angular/core';

import { AuthService } from '../../core/auth/auth.service';
import { authInterceptor } from '../../core/auth/auth.interceptor';
import { BuyerSearchService } from '../../core/services/buyer-search.service';
import { SupplierComparisonComponent } from './comparison/supplier-comparison.component';
import { BuyerPassportViewerComponent } from './suppliers/buyer-passport-viewer.component';
import { BuyerOnboardingComponent } from './onboarding/buyer-onboarding.component';
import { OnboardingService } from '../../core/services/onboarding.service';
import { BuyerTrustScoreService } from '../../core/services/buyer-trust-score.service';

describe('Supplier Authorization Handling (401/403/404/5xx)', () => {
  afterEach(() => {
    localStorage.clear();
  });

  describe('authInterceptor 403 isolation', () => {
    let http: HttpClient;
    let httpMock: HttpTestingController;
    let authService: AuthService;
    let router: Router;

    beforeEach(() => {
      localStorage.clear();
      TestBed.configureTestingModule({
        providers: [
          provideRouter([]),
          provideHttpClient(withInterceptors([authInterceptor])),
          provideHttpClientTesting()
        ]
      });

      http = TestBed.inject(HttpClient);
      httpMock = TestBed.inject(HttpTestingController);
      authService = TestBed.inject(AuthService);
      router = TestBed.inject(Router);
      spyOn(router, 'navigate').and.returnValue(Promise.resolve(true));
      spyOn(authService, 'clearSessionAndRedirect').and.callThrough();
    });

    afterEach(() => {
      httpMock.verify();
    });

    it('passes 403 through without refreshing token, logging out, or redirecting to login', () => {
      localStorage.setItem('veripass_token', 'supplier-jwt');
      localStorage.setItem('veripass_refresh_token', 'supplier-refresh');
      authService.token.set('supplier-jwt');
      authService.currentUser.set({
        id: 'u-sup',
        email: 'sup@veripass.in',
        firstName: 'Sup',
        lastName: 'User',
        role: 'SUPPLIER',
        permissions: []
      });

      let caughtStatus = 0;
      http.get('http://localhost:5000/api/v1/suppliers').subscribe({
        error: err => (caughtStatus = err.status)
      });

      const req = httpMock.expectOne('http://localhost:5000/api/v1/suppliers');
      req.flush({ message: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });

      expect(caughtStatus).toBe(403);
      expect(authService.clearSessionAndRedirect).not.toHaveBeenCalled();
      expect(authService.token()).toBe('supplier-jwt');
      expect(router.navigate).not.toHaveBeenCalledWith(['/auth/login']);
    });
  });

  describe('BuyerSearchService authorization & error handling', () => {
    let service: BuyerSearchService;
    let httpMock: HttpTestingController;
    let authService: AuthService;

    beforeEach(() => {
      localStorage.clear();
      TestBed.configureTestingModule({
        providers: [
          provideRouter([]),
          provideHttpClient(),
          provideHttpClientTesting(),
          BuyerSearchService
        ]
      });

      authService = TestBed.inject(AuthService);
      httpMock = TestBed.inject(HttpTestingController);
      // Initial constructor skips HTTP when token is null
      service = TestBed.inject(BuyerSearchService);
    });

    afterEach(() => {
      httpMock.verify();
    });

    it('prevents SUPPLIER users from firing /api/v1/suppliers and surfaces 403 state', () => {
      authService.token.set('sup-token');
      authService.currentUser.set({
        id: 'u1',
        email: 'sup@veripass.in',
        firstName: 'Sup',
        lastName: 'User',
        role: 'SUPPLIER',
        permissions: []
      });

      service.loadSuppliersFromBackend();
      httpMock.expectNone('http://localhost:5000/api/v1/suppliers');
      httpMock.expectNone('http://localhost:5000/api/v1/shortlists');

      expect(service.errorStatus()).toBe(403);
      expect(service.errorMessage()).toContain('Access denied');
      expect(service.suppliers()).toEqual([]);
    });

    it('clears stale suppliers and exposes explicit 403 error if backend denies BUYER call', () => {
      authService.token.set('buyer-token');
      authService.currentUser.set({
        id: 'u2',
        email: 'buyer@veripass.in',
        firstName: 'Buy',
        lastName: 'User',
        role: 'BUYER',
        permissions: []
      });
      service.suppliers.set([{ id: 'stale-1', name: 'Stale Vendor' } as any]);

      service.loadSuppliersFromBackend();

      const shortReq = httpMock.expectOne('http://localhost:5000/api/v1/shortlists');
      shortReq.flush([]);

      const supReq = httpMock.expectOne('http://localhost:5000/api/v1/suppliers');
      supReq.flush({ message: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });

      expect(service.suppliers()).toEqual([]);
      expect(service.errorStatus()).toBe(403);
      expect(service.errorMessage()).toContain('Access denied');
    });

    it('allows retry on 5xx errors and loads authorized suppliers', () => {
      authService.token.set('buyer-token');
      authService.currentUser.set({
        id: 'u2',
        email: 'buyer@veripass.in',
        firstName: 'Buy',
        lastName: 'User',
        role: 'BUYER',
        permissions: []
      });

      service.loadSuppliersFromBackend();
      httpMock.expectOne('http://localhost:5000/api/v1/shortlists').flush([]);
      httpMock.expectOne('http://localhost:5000/api/v1/suppliers').flush({}, { status: 500, statusText: 'Server Error' });

      expect(service.errorStatus()).toBe(500);
      expect(service.errorMessage()).toContain('service error');

      service.loadSuppliersFromBackend();
      httpMock.expectOne('http://localhost:5000/api/v1/shortlists').flush([]);
      httpMock.expectOne('http://localhost:5000/api/v1/suppliers').flush([
        {
          businessId: 'sup-1',
          legalName: 'Authorized Supplier',
          pan: 'AA******3R',
          trustScore: 88,
          verificationStatus: 'VERIFIED',
          verifiedCredentials: ['GST']
        }
      ]);
      httpMock.expectOne('http://localhost:5000/api/v1/buyers/me/trust-scores/batch').flush([]);

      expect(service.errorStatus()).toBeNull();
      expect(service.errorMessage()).toBeNull();
      expect(service.suppliers().length).toBe(1);
      expect(service.suppliers()[0].pan).toBe('AA******3R');
    });
  });

  describe('SupplierComparisonComponent authorization & error state', () => {
    it('does not show stale fallback data on 403 and displays access denied UI', async () => {
      const httpMock = {
        get: jasmine.createSpy('get').and.returnValue(throwError(() => ({ status: 403 })))
      };
      const searchMock = {
        suppliers: signal([{ id: 'sup-1', name: 'Cached Vendor', trustScore: 85 }]),
        selectedForCompare: signal(['sup-1']),
        getSupplierById: () => ({ id: 'sup-1', name: 'Cached Vendor', trustScore: 85 }),
        loadSuppliersFromBackend: jasmine.createSpy('loadSuppliersFromBackend')
      };

      await TestBed.configureTestingModule({
        imports: [SupplierComparisonComponent],
        providers: [
          provideRouter([]),
          { provide: HttpClient, useValue: httpMock },
          { provide: BuyerSearchService, useValue: searchMock },
          {
            provide: ActivatedRoute,
            useValue: { queryParamMap: of(convertToParamMap({ ids: 'sup-1' })) }
          }
        ]
      }).compileComponents();

      const fixture = TestBed.createComponent(SupplierComparisonComponent);
      fixture.detectChanges();

      const comp = fixture.componentInstance;
      expect(comp.comparedSuppliers()).toEqual([]);
      expect(comp.errorStatus()).toBe(403);
      expect(comp.errorMessage()).toContain('Access denied');
    });
  });

  describe('BuyerPassportViewerComponent authorization & not-found state', () => {
    it('renders explicit 403 error message instead of blank screen when access is denied', async () => {
      const httpMock = {
        get: jasmine.createSpy('get').and.returnValue(throwError(() => ({ status: 403 })))
      };
      const searchMock = {
        getSupplierById: () => undefined,
        filteredSuppliers: signal([])
      };
      const trustScoreMock = {
        getSupplierTrustScore: jasmine.createSpy('getSupplierTrustScore').and.returnValue(throwError(() => ({ status: 403 })))
      };
      const authMock = {
        currentUser: signal({ currentOrganizationId: 'org-1', role: 'BUYER' })
      };

      await TestBed.configureTestingModule({
        imports: [BuyerPassportViewerComponent],
        providers: [
          provideRouter([]),
          { provide: HttpClient, useValue: httpMock },
          { provide: BuyerSearchService, useValue: searchMock },
          { provide: BuyerTrustScoreService, useValue: trustScoreMock },
          { provide: AuthService, useValue: authMock },
          {
            provide: ActivatedRoute,
            useValue: { paramMap: of(convertToParamMap({ supplierId: 'sup-hidden' })) }
          }
        ]
      }).compileComponents();

      const fixture = TestBed.createComponent(BuyerPassportViewerComponent);
      fixture.detectChanges();

      const comp = fixture.componentInstance;
      expect(comp.supplier()).toBeUndefined();
      expect(comp.errorStatus()).toBe(403);
      expect(comp.errorMessage()).toContain('Access denied');
      expect((fixture.nativeElement as HTMLElement).textContent).toContain('Access Denied (403)');
    });
  });

  describe('BuyerOnboardingComponent supplier search 403 state', () => {
    it('sets supplierSearchError without logging out when onboarding supplier search returns 403', async () => {
      const onboardingMock = {
        getOnboardingRequests: jasmine.createSpy('getOnboardingRequests').and.returnValue(of({ items: [], totalCount: 0, statusCounts: {} })),
        getRequirementsCatalogue: jasmine.createSpy('getRequirementsCatalogue').and.returnValue(of([])),
        searchSuppliers: jasmine.createSpy('searchSuppliers').and.returnValue(throwError(() => ({ status: 403 })))
      };
      const searchMock = {
        suppliers: signal([]),
        loadSuppliersFromBackend: jasmine.createSpy('loadSuppliersFromBackend')
      };
      const trustMock = {
        getBatchTrustScores: jasmine.createSpy('getBatchTrustScores').and.returnValue(of([]))
      };

      await TestBed.configureTestingModule({
        imports: [BuyerOnboardingComponent],
        providers: [
          provideRouter([]),
          { provide: OnboardingService, useValue: onboardingMock },
          { provide: BuyerSearchService, useValue: searchMock },
          { provide: BuyerTrustScoreService, useValue: trustMock }
        ]
      }).compileComponents();

      const fixture = TestBed.createComponent(BuyerOnboardingComponent);
      fixture.detectChanges();

      const comp = fixture.componentInstance;
      comp.openStartModal();
      comp.executeSupplierSearch();

      expect(comp.supplierSearchResults()).toEqual([]);
      expect(comp.supplierSearchErrorStatus()).toBe(403);
      expect(comp.supplierSearchError()).toContain('Access denied');
    });
  });
});
