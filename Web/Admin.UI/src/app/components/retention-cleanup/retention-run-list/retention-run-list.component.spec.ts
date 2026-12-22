import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';

import { IPagedRetentionRuns } from '../../../interfaces/report/retention-run.interface';
import { RetentionRunService } from '../../../services/gateway/report/retention-run.service';
import { RetentionRunListComponent } from './retention-run-list.component';

describe('RetentionRunListComponent', () => {
  it('ignores the answer of a page that a newer request replaced', () => {
    const answers: Subject<IPagedRetentionRuns>[] = [];
    const service = jasmine.createSpyObj<RetentionRunService>('RetentionRunService', ['search']);
    service.search.and.callFake(() => {
      const answer = new Subject<IPagedRetentionRuns>();
      answers.push(answer);

      return answer;
    });
    TestBed.configureTestingModule({
      imports: [RetentionRunListComponent],
      providers: [provideRouter([]), { provide: RetentionRunService, useValue: service }]
    });
    const component = TestBed.createComponent(RetentionRunListComponent).componentInstance;
    const pageOf = (totalCount: number): IPagedRetentionRuns =>
      ({ records: [], metadata: { pageSize: 10, pageNumber: 1, totalCount, totalPages: 1 } });

    component.ngOnInit();
    component.onPage({ pageIndex: 1, pageSize: 10, length: 20 });
    answers[1].next(pageOf(20));
    answers[0].next(pageOf(5));

    expect(service.search.calls.allArgs()).toEqual([[1, 10], [2, 10]]);
    expect(component.totalCount).toBe(20);
  });
});
