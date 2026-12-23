import {render} from '@testing-library/react';
import {describe, expect, it} from 'vitest';
import {Icon} from './Icon';
import {TASK_STATUS} from '../shared/appConstants';

describe('Icon', () => {
  it('is decorative and keeps its proportions at the given height', () => {
    const {container} = render(<Icon name="openDrawer" size={18} />);
    const svg = container.querySelector('svg');
    expect(svg?.getAttribute('aria-hidden')).toBe('true');
    expect(svg?.getAttribute('height')).toBe('18');
    expect(svg?.getAttribute('width')).toBe('22');
  });
});

describe('Icon with a status', () => {
  it('is hidden from assistive technology, as its state is always shown in text beside it', () => {
    const {container} = render(<Icon status={TASK_STATUS.DONE} />);
    expect(container.firstElementChild?.getAttribute('aria-hidden')).toBe('true');
  });

  it('draws a glyph for every state but In progress and Errors to fix, which are half-filled dots', () => {
    const glyphs = Object.values(TASK_STATUS).map(status => {
      const {container, unmount} = render(<Icon status={status} />);
      const hasGlyph = Boolean(container.querySelector('svg'));
      unmount();
      return [status, hasGlyph];
    });
    expect(Object.fromEntries(glyphs)).toEqual({none: true, progress: false, errors: false, done: true, attention: true, locked: true});
  });

  it('marks Errors to fix apart from In progress', () => {
    const {container} = render(<Icon status={TASK_STATUS.ERRORS} />);
    expect(container.firstElementChild?.className).toContain('nhsn-link__ds-status--errors');
  });
});
