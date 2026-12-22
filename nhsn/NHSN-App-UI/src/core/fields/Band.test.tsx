import {render, screen} from '@testing-library/react';
import {describe, expect, it} from 'vitest';
import {Band} from './Band';

describe('Band', () => {
  it('is a region named by its title, holding its actions', () => {
    render(
      <Band
        icon="file"
        title="Instructions and Technical Worksheets"
        description="Download the onboarding packet to share with IT."
        actions={<button type="button">Download</button>}
      />
    );
    const region = screen.getByRole('region', {name: 'Instructions and Technical Worksheets'});
    expect(region.textContent).toContain('Download the onboarding packet to share with IT.');
    expect(screen.getByRole('button', {name: 'Download'})).toBeTruthy();
  });
});
