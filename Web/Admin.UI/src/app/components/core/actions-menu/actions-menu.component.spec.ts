import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NoopAnimationsModule } from '@angular/platform-browser/animations';

import { ActionsMenuComponent, MenuSection } from './actions-menu.component';
import { tooltipOf } from '../tooltip/tooltip.testing';

type Action = 'open' | 'copy' | 'remove';

@Component({
  imports: [ActionsMenuComponent],
  template: `<app-actions-menu [sections]="sections()" [label]="label()" (action)="picked = $event" />`
})
class HostComponent {
  readonly sections = signal<MenuSection<Action>[]>([
    [{ action: 'open', label: 'Open' }, { action: 'copy', label: 'Copy' }],
    [],
    [{ action: 'remove', label: 'Remove', danger: true }]
  ]);
  readonly label = signal('More actions');
  picked: Action | undefined;
}

describe('ActionsMenuComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  const trigger = () => fixture.nativeElement.querySelector('.more-btn') as HTMLButtonElement;
  const panel = () => document.querySelector('.app-actions-menu-panel') as HTMLElement | null;
  const open = () => { trigger().click(); fixture.detectChanges(); };

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HostComponent, NoopAnimationsModule] });
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
  });

  afterEach(() => document.querySelectorAll('.cdk-overlay-container').forEach(el => (el.innerHTML = '')));

  it('labels the button for screen readers and as a tooltip', () => {
    expect(trigger().getAttribute('aria-label')).toBe('More actions');
    expect(tooltipOf(trigger())).toBe('More actions');
  });

  it('draws every item, with one divider between the non-empty groups', () => {
    open();
    const items = Array.from(panel()!.querySelectorAll('[mat-menu-item]')).map(el => el.textContent?.trim());
    expect(items).toEqual(['Open', 'Copy', 'Remove']);
    expect(panel()!.querySelectorAll('mat-divider').length).toBe(1);
  });

  it('marks danger items', () => {
    open();
    const remove = Array.from(panel()!.querySelectorAll('[mat-menu-item]')).find(el => el.textContent?.includes('Remove'));
    expect(remove?.classList).toContain('danger');
  });

  it('emits the action of the clicked item', () => {
    open();
    const copy = Array.from(panel()!.querySelectorAll<HTMLElement>('[mat-menu-item]')).find(el => el.textContent?.includes('Copy'));
    copy!.click();
    expect(fixture.componentInstance.picked).toBe('copy');
  });

  it('draws an item\'s icon, marks the main one, and lists a disabled one that cannot be chosen', () => {
    fixture.componentInstance.sections.set([[
      { action: 'open', label: 'Open', icon: 'add', primary: true },
      { action: 'copy', label: 'Copy', icon: 'copy', disabled: true }
    ]]);
    fixture.detectChanges();
    open();
    const [openItem, copyItem] = Array.from(panel()!.querySelectorAll<HTMLButtonElement>('[mat-menu-item]'));
    expect(openItem.querySelector('svg.menu-icon')).not.toBeNull();
    expect(openItem.classList).toContain('primary');
    expect(copyItem.disabled).toBeTrue();
    copyItem.click();
    expect(fixture.componentInstance.picked).toBeUndefined();
  });

  it('disables the button when there is nothing to offer', () => {
    fixture.componentInstance.sections.set([[], []]);
    fixture.detectChanges();
    expect(trigger().disabled).toBeTrue();
  });
});
