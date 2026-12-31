import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';

import { IRubricSearchPage, IRubricSearchRequest, IRubricSettings } from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService, SERVICE_UNREACHABLE } from '../../../services/gateway/validation/rubric.service';
import { tooltipOf } from '../../core/tooltip/tooltip.testing';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { SETTINGS_RETRY_MS } from '../rubric-v2-shared/settings-labels';
import {
  defaultColumns, fixedColumns, LIST_STATE_KEY, ListState, listColumns, loadFonts, NO_OWNER, readListState, rubricKpis, saveListState,
  RubricListV2Component, searchRequest, shownColumnsFrom
} from './rubric-list-v2.component';

describe('rubric list v2', () => {
  it('sends the page, the search, every filter and the sort to the API', () => {
    expect(searchRequest(2, 10, '  labs ', ['DRAFT', 'RETIRED'], ['TERMINOLOGY'], ['QA team'], { key: 'rubricId', dir: 'asc' })).toEqual({
      page: 1, size: 10, search: 'labs', status: ['DRAFT', 'RETIRED'], dimension: ['TERMINOLOGY'], owner: ['QA team'], noOwner: undefined,
      sort: 'rubricId,asc'
    });
    expect(searchRequest(1, 25, '', [], [], [], null)).toEqual({
      page: 0, size: 25, search: undefined, status: undefined, dimension: undefined, owner: undefined, noOwner: undefined, sort: undefined
    });
  });

  it('sends No owner as noOwner, never as an owner', () => {
    expect(searchRequest(1, 10, '', [], [], ['QA team', NO_OWNER], null)).toEqual(jasmine.objectContaining({ owner: ['QA team'], noOwner: true }));
    expect(searchRequest(1, 10, '', [], [], [NO_OWNER], null)).toEqual(jasmine.objectContaining({ owner: undefined, noOwner: true }));
  });

  it('finds the always-shown columns by the settings, not by their names', () => {
    const column = (name: string, isOptional: boolean) => ({ name, label: name.toUpperCase(), isFilterable: false, isSortable: false, isOptional });
    const settings = { rubricListColumns: [column('rubricId', false), column('status', true), column('actions', false)] };
    expect(fixedColumns(settings as never).map(c => c.label)).toEqual(['RUBRICID', 'ACTIONS']);
    expect(fixedColumns(null)).toEqual([]);
  });

  it('takes the optional columns from the settings, in their order, and nothing without them', () => {
    const column = (name: string, isOptional: boolean) => ({ name, label: name, isFilterable: false, isSortable: false, isOptional });
    const settings = { rubricListColumns: [column('rubricTitle', false), column('status', true), column('newField', true), column('actions', false)] };
    expect(listColumns(settings as never).map(c => [c.key, c.width])).toEqual([['status', 170], ['newField', 150]]);
    expect(listColumns(null)).toEqual([]);
  });

  it('starts with only the columns the service selects by default, all when it does not say', () => {
    const column = (name: string, isDefaultSelected?: boolean) =>
      ({ name, label: name, isFilterable: false, isSortable: false, isOptional: true, isDefaultSelected });
    const columns = listColumns({ rubricListColumns: [column('status', true), column('rubricOwner', false), column('updatedAt')] } as never);
    expect(defaultColumns(columns)).toEqual(['status', 'updatedAt']);
  });

  it('fills the KPI cards from the status counts, missing statuses as zero', () => {
    expect(rubricKpis({ DRAFT: 14, PUBLISHED: 2, RETIRED: 1 }).map(kpi => kpi.value)).toEqual([17, 14, 2, 1]);
    expect(rubricKpis({ DRAFT: 3 }).map(kpi => kpi.value)).toEqual([3, 3, 0, 0]);
  });

  it('remembers the search, filters, sort and paging, and reads them back', () => {
    const store = new Map<string, string>();
    const storage = { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => void store.set(k, v) };
    const state: ListState = {
      search: 'labs', statuses: ['DRAFT'], dimensions: ['TERMINOLOGY'], owners: ['QA team'],
      sort: { key: 'updatedAt', dir: 'desc' }, page: 3, pageSize: 25, columns: ['status'], expanded: { 'labs-dq': true }
    };
    expect(readListState(storage, [10, 25, 50])).toBeNull();
    saveListState(storage, state);
    expect(readListState(storage, [10, 25, 50])).toEqual(state);
  });

  it('drops what does not make sense in a saved state instead of failing', () => {
    const storage = (value: string) => ({ getItem: (k: string) => k === LIST_STATE_KEY ? value : null });
    expect(readListState(storage('not json'), [10, 25])).toBeNull();
    expect(readListState(storage(JSON.stringify({
      search: 5, statuses: ['DRAFT', 'GONE', 7], owners: 'x', sort: { key: 'id', dir: 'up' }, page: -2, pageSize: 999,
      columns: 'status', expanded: { a: true, b: 'yes' }
    })), [10, 25])).toEqual({
      search: '', statuses: ['DRAFT'], dimensions: [], owners: [], sort: null, page: 1, pageSize: 10, columns: null, expanded: { a: true }
    });
  });

  it('shows the saved columns first, and the service defaults when none were saved or none is still listed', () => {
    const columns = listColumns({ rubricListColumns: ['status', 'rubricOwner', 'updatedAt']
      .map(name => ({ name, label: name, isFilterable: false, isSortable: false, isOptional: true })) } as never);
    const defaults = ['status', 'updatedAt'];
    expect(shownColumnsFrom(null, columns, defaults)).toEqual(defaults);
    expect(shownColumnsFrom(['rubricOwner', 'gone', 'status'], columns, defaults)).toEqual(['rubricOwner', 'status']);
    expect(shownColumnsFrom(['gone'], columns, defaults)).toEqual(defaults);
    expect(shownColumnsFrom([], columns, defaults)).toEqual([]);
  });

  describe('when the settings cannot be read', () => {
    const page: IRubricSearchPage = { content: [], page: 0, size: 10, totalElements: 0, totalPages: 0, statusCounts: {} } as IRubricSearchPage;
    const settings = { rubricListColumns: [
      { name: 'rubricId', label: 'Rubric', isFilterable: false, isSortable: true, isOptional: false, isDefaultSelected: true },
      { name: 'status', label: 'Status', isFilterable: true, isSortable: false, isOptional: true, isDefaultSelected: true },
      { name: 'actions', label: 'Actions', isFilterable: false, isSortable: false, isOptional: false, isDefaultSelected: true }
    ] } as IRubricSettings;
    let service: jasmine.SpyObj<RubricService>;

    beforeEach(() => {
      sessionStorage.removeItem(LIST_STATE_KEY);
      service = jasmine.createSpyObj<RubricService>('RubricService', ['getSettings', 'getVersionOwners', 'searchRubrics'],
        { settingsError: 'The Validation service could not be reached.' });
      service.getSettings.and.returnValue(of(null));
      service.getVersionOwners.and.returnValue(of([]));
      service.searchRubrics.and.returnValue(of(page));
      TestBed.configureTestingModule({
        imports: [RubricListV2Component],
        providers: [provideRouter([]), provideNoopAnimations(), { provide: RubricService, useValue: service }]
      });
    });
    afterEach(() => sessionStorage.removeItem(LIST_STATE_KEY));

    it('says so in plain words once a quiet second read fails too, and shows the columns once Try again reads them', fakeAsync(() => {
      const words = RUBRIC_V2_TEXT.settingsAlert;
      const fixture = TestBed.createComponent(RubricListV2Component);
      fixture.detectChanges();
      const el = fixture.nativeElement as HTMLElement;
      const alert = () => el.querySelector('.rubric-list__settings-alert');
      expect(alert()).withContext('nothing shows while the second read waits').toBeNull();
      tick(SETTINGS_RETRY_MS);
      fixture.detectChanges();
      expect(service.getSettings).toHaveBeenCalledTimes(2);
      expect(alert()?.getAttribute('role')).toBe('alert');
      expect(alert()?.textContent).toContain(words.heading);
      expect(alert()?.textContent).toContain(words.list);
      expect(alert()?.querySelector('details')?.textContent).toContain(words.reason('The Validation service could not be reached.'));
      expect(alert()?.textContent).not.toContain(words.keepsFailing);
      expect(el.querySelector('table')).withContext('the rubrics are still listed').not.toBeNull();

      (alert()!.querySelector('button') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(alert()?.textContent).withContext('Try again failed too').toContain(words.keepsFailing);

      service.getSettings.and.returnValue(of(settings));
      (alert()!.querySelector('button') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(alert()).toBeNull();
      expect(Array.from(el.querySelectorAll('table thead th')).map(th => th.textContent?.trim())).toContain('Status');
    }));

    it('shows only the service-down message when the service cannot be reached, and the page again once Try again reaches it', fakeAsync(() => {
      service.searchRubrics.and.returnValue(throwError(() => new RubricApiError(SERVICE_UNREACHABLE, 502)));
      const fixture = TestBed.createComponent(RubricListV2Component);
      fixture.detectChanges();
      tick(SETTINGS_RETRY_MS);
      fixture.detectChanges();
      const el = fixture.nativeElement as HTMLElement;
      const down = () => el.querySelector('rb-service-down');
      expect(down()?.textContent).toContain(RUBRIC_V2_TEXT.serviceDown.heading);
      expect(el.querySelector('table')).withContext('no empty table that looks like data').toBeNull();
      expect(el.querySelector('app-kpi-card')).withContext('no counts of 0').toBeNull();
      expect(el.querySelector('.rubric-list__settings-alert')).withContext('not the settings banner as well').toBeNull();
      expect(el.querySelector('.rubric-list__alert')).withContext('not the list error as well').toBeNull();

      service.searchRubrics.and.returnValue(of(page));
      service.getSettings.and.returnValue(of(settings));
      const settingsReads = service.getSettings.calls.count();
      (down()!.querySelector('button') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(service.getSettings.calls.count()).withContext('Try again reads the settings too').toBe(settingsReads + 1);
      expect(down()).toBeNull();
      expect(el.querySelector('table')).not.toBeNull();
    }));

    it('keeps the list error alone when the failure is not the service being down', fakeAsync(() => {
      service.searchRubrics.and.returnValue(throwError(() => new RubricApiError('The search could not be run.', 400)));
      const fixture = TestBed.createComponent(RubricListV2Component);
      fixture.detectChanges();
      tick(SETTINGS_RETRY_MS);
      fixture.detectChanges();
      const el = fixture.nativeElement as HTMLElement;
      expect(el.querySelector('rb-service-down')).toBeNull();
      expect(el.querySelector('.rubric-list__alert')?.textContent).toContain('The search could not be run.');
    }));

    it('opens a rubric only while more than one of its versions is listed, even one opened by hand', () => {
      const list = TestBed.createComponent(RubricListV2Component).componentInstance;
      const rubric = (versions: number) => ({ rubricId: 'a', versions: Array.from({ length: versions }, () => ({})) }) as never;
      list.setStatusFilter(['DRAFT']);
      expect(list.isOpen(rubric(3))).withContext('a status filter opens it').toBeTrue();
      expect(list.isOpen(rubric(1))).withContext('its own row already shows the one version').toBeFalse();
      list.expanded = { a: true };
      expect(list.isOpen(rubric(1))).toBeFalse();
      expect(list.isOpen(rubric(2))).withContext('the choice is kept').toBeTrue();
    });

    it('shows the rubric id in the tooltip, and an owner over 10 characters cut with the whole name in one', () => {
      service.getSettings.and.returnValue(of({ rubricListColumns: [
        ...settings.rubricListColumns!, { name: 'rubricOwner', label: 'Owner', isFilterable: false, isSortable: false, isOptional: true, isDefaultSelected: true }
      ] } as IRubricSettings));
      const row = (rubricId: string, owner: string) => ({ rubricId, versions: [{ semver: '1.0.0', status: 'DRAFT', owner }] });
      service.searchRubrics.and.returnValue(of({ ...page, content: [row('labs-dq', '12345678901'), row('meds-dq', '1234567890')], totalElements: 2 } as unknown as IRubricSearchPage));
      const fixture = TestBed.createComponent(RubricListV2Component);
      fixture.detectChanges();
      const tip = (selector: string) => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll(selector), tooltipOf);
      expect(tip('.rubric-list__title')).toEqual(['labs-dq', 'meds-dq']);
      expect(tip('.rubric-list__owner')).withContext('only the long owner').toEqual(['12345678901']);
      const text = fixture.nativeElement.querySelector('tbody').textContent;
      expect(text).toContain('1234567890…');
      expect(fixture.nativeElement.querySelector('.rubric-list__title').hasAttribute('title')).toBeFalse();
    });

    it('forgets the rows opened by hand when the search or a filter changes, and keeps them when sorting or paging', fakeAsync(() => {
      const list = TestBed.createComponent(RubricListV2Component).componentInstance;
      const saved = () => JSON.parse(sessionStorage.getItem(LIST_STATE_KEY)!).expanded;
      const keeps: [string, () => void][] = [
        ['sort', () => list.sortBy('rubricId')], ['page size', () => list.reload()],
        ['page', () => { list.pages = 2; list.goTo(2); }]
      ];
      const forgets: [string, () => void][] = [
        ['status', () => list.setStatusFilter(['DRAFT'])], ['dimension', () => list.setDimensionFilter(['CONFORMANCE'])],
        ['owner', () => list.setOwnerFilter(['me'])], ['search', () => { list.searchChanged(); tick(1000); }],
        ['clear search', () => list.clearSearch()], ['clear all', () => list.clearAll()],
        ['hidden column', () => { list.statusFilter = ['DRAFT']; list.shownColumns = []; list.columnsChanged(); }]
      ];
      for (const [name, change] of keeps) {
        list.expanded = { a: true };
        change();
        expect(saved()).withContext(name).toEqual({ a: true });
      }
      for (const [name, change] of forgets) {
        list.expanded = { a: false };
        change();
        expect(saved()).withContext(name).toEqual({});
      }
    }));

    it('clears the filter of a column that is hidden, and keeps the others', fakeAsync(() => {
      service.getSettings.and.returnValue(of(settings));
      const fixture = TestBed.createComponent(RubricListV2Component);
      fixture.detectChanges();
      const list = fixture.componentInstance;
      list.setStatusFilter(['DRAFT']);
      list.search = 'labs';

      list.shownColumns = [];
      list.columnsChanged();
      expect(service.searchRubrics.calls.mostRecent().args[0]).toEqual(jasmine.objectContaining({ status: undefined, search: 'labs' }));
      expect(JSON.parse(sessionStorage.getItem(LIST_STATE_KEY)!)).toEqual(jasmine.objectContaining({ statuses: [], columns: [] }));

      const calls = service.searchRubrics.calls.count();
      list.shownColumns = ['status'];
      list.columnsChanged();
      expect(service.searchRubrics.calls.count()).withContext('showing a column asks nothing').toBe(calls);
      expect(JSON.parse(sessionStorage.getItem(LIST_STATE_KEY)!).columns).withContext('but is remembered').toEqual(['status']);
    }));

    it('sends no remembered filter or sort until the settings load, keeps them meanwhile, then applies them', fakeAsync(() => {
      sessionStorage.setItem(LIST_STATE_KEY, JSON.stringify(
        { search: 'labs', statuses: ['RETIRED'], sort: { key: 'rubricId', dir: 'desc' }, page: 2, pageSize: 25 }));
      const sent = () => service.searchRubrics.calls.mostRecent().args[0];
      const fixture = TestBed.createComponent(RubricListV2Component);
      fixture.detectChanges();
      tick(SETTINGS_RETRY_MS);

      // the visible search and page size apply; the hidden filter, its page and the sort do not
      expect(sent()).toEqual(jasmine.objectContaining({ search: 'labs', size: 25, page: 0, status: undefined, sort: undefined }));
      expect(JSON.parse(sessionStorage.getItem(LIST_STATE_KEY)!)).withContext('kept for when the settings load')
        .toEqual(jasmine.objectContaining({ statuses: ['RETIRED'], sort: { key: 'rubricId', dir: 'desc' }, page: 2 }));

      service.getSettings.and.returnValue(of(settings));
      fixture.componentInstance.retrySettings();
      expect(sent()).toEqual(jasmine.objectContaining({ status: ['RETIRED'], sort: 'rubricId,desc', page: 1 }));
    }));
  });
});
