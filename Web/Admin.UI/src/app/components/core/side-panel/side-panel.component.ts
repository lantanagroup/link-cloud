import { CdkTrapFocus } from '@angular/cdk/a11y';
import { Component, input, output } from '@angular/core';

let nextId = 0;

/**
 * A dialog that slides in from the right over a dimmed page. Content goes in the body; an element marked
 * `sidePanelFooter` goes in the footer. Focus stays inside while it is open and returns where it was after.
 */
@Component({
  selector: 'app-side-panel',
  imports: [CdkTrapFocus],
  templateUrl: './side-panel.component.html',
  styleUrl: './side-panel.component.scss',
  host: { '(document:keydown.escape)': 'closed.emit()' }
})
export class SidePanelComponent {
  readonly heading = input.required<string>();
  readonly subheading = input('');
  readonly closed = output<void>();

  readonly headingId = `side-panel-heading-${nextId++}`;
}
