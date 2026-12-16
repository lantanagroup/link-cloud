import { provideZoneChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';

import { AdminDashboardComponent } from './admin-dashboard.component';
import { ReportService } from '../../../services/gateway/report/report.service';
import { UserProfileService } from '../../../services/user-profile.service';

describe('AdminDashboardComponent', () => {
  let reports: jasmine.SpyObj<ReportService>;
  let fixture: ComponentFixture<AdminDashboardComponent>;

  const warning = (): HTMLElement | null => fixture.nativeElement.querySelector('[data-testid="stuck-reports-warning"]');
  const count = (): string | undefined =>
    fixture.nativeElement.querySelector('[data-testid="stuck-reports-count"]')?.textContent?.trim();

  async function create(): Promise<void> {
    fixture = TestBed.createComponent(AdminDashboardComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    sessionStorage.removeItem('returnUrl');
    reports = jasmine.createSpyObj<ReportService>('ReportService', ['countStuckReports']);
    reports.countStuckReports.and.returnValue(of(0));

    await TestBed.configureTestingModule({
      imports: [AdminDashboardComponent],
      providers: [
        // The app is bootstrapped with zone change detection (main.ts), and this component relies on it.
        provideZoneChangeDetection(),
        provideRouter([{ path: 'tenant', children: [] }]),
        { provide: ReportService, useValue: reports },
        { provide: UserProfileService, useValue: { getProfile: () => Promise.resolve({ firstName: 'Ada', lastName: 'Lovelace' }) } }
      ]
    }).compileComponents();
  });

  afterEach(() => sessionStorage.removeItem('returnUrl'));

  it('shows no warning when no report is stuck', async () => {
    await create();

    expect(reports.countStuckReports).toHaveBeenCalledTimes(1);
    expect(warning()).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Welcome Ada Lovelace');
  });

  it('says how many reports are stuck and links to the list of them', async () => {
    reports.countStuckReports.and.returnValue(of(3));

    await create();

    expect(warning()?.getAttribute('role')).toBe('status');
    expect(count()).toBe('3 reports are stuck.');
    // An ad hoc report can be stuck before its reporting period ends, so the wording does not mention the period.
    expect(warning()?.textContent).toContain('They have not finished long after they should have.');
    expect(warning()?.textContent).not.toContain('reporting period');
    const link: HTMLAnchorElement = fixture.nativeElement.querySelector('[data-testid="stuck-reports-link"]');
    expect(link.getAttribute('href')).toBe('/reports?stuck=true');
  });

  it('uses the singular for one stuck report', async () => {
    reports.countStuckReports.and.returnValue(of(1));

    await create();

    expect(count()).toBe('1 report is stuck.');
    expect(warning()?.textContent).toContain('It has not finished long after it should have.');
  });

  it('shows no warning when the count cannot be read', async () => {
    reports.countStuckReports.and.returnValue(throwError(() => new Error('down')));

    await create();

    expect(warning()).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Welcome Ada Lovelace');
  });

  it('does not ask for the count when it is only passing through to the page the user came for', async () => {
    sessionStorage.setItem('returnUrl', '/tenant');

    await create();

    expect(reports.countStuckReports).not.toHaveBeenCalled();
  });
});
