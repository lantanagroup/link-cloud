import { ComponentFixture, TestBed } from '@angular/core/testing';

import { SubPreQualReportSummaryComponent } from './sub-pre-qual-report-summary.component';

describe('SubPreQualReportSummaryComponent', () => {
  let component: SubPreQualReportSummaryComponent;
  let fixture: ComponentFixture<SubPreQualReportSummaryComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SubPreQualReportSummaryComponent]
    })
    .compileComponents();

    fixture = TestBed.createComponent(SubPreQualReportSummaryComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  function control(): HTMLElement {
    return fixture.nativeElement.querySelector('[data-testid="download-pre-qual-control"]');
  }

  it('offers the download when nothing blocks it', () => {
    const emitted = jasmine.createSpy('downloadReport');
    component.downloadReport.subscribe(emitted);

    expect(control().getAttribute('tabindex')).toBeNull();
    expect(control().getAttribute('aria-label')).toBeNull();
    expect(control().querySelector('button')!.disabled).toBeFalse();
    control().querySelector('button')!.click();
    expect(emitted).toHaveBeenCalledTimes(1);
  });

  // LEGLINK-1216: a disabled button leaves the tab order, so the wrapper is focusable and carries the reason.
  it('disables the download and says why once the clinical data is unavailable', () => {
    const reason = "Unavailable: this report's clinical data has been removed.";
    const emitted = jasmine.createSpy('downloadReport');
    component.downloadReport.subscribe(emitted);
    fixture.componentRef.setInput('downloadBlockedReason', reason);
    fixture.detectChanges();

    expect(control().getAttribute('tabindex')).toBe('0');
    expect(control().getAttribute('aria-label')).toBe(reason);
    expect(control().querySelector('button')!.disabled).toBeTrue();
    // The host element still receives a click on it, so the component has to refuse as well.
    control().querySelector('vd-button')!.dispatchEvent(new MouseEvent('click', {bubbles: true}));
    expect(emitted).not.toHaveBeenCalled();
  });
});
