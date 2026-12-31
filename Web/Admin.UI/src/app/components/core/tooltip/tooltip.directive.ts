import { Directive, inject } from '@angular/core';
import { MatTooltip } from '@angular/material/tooltip';

/**
 * The app's own tooltip: Angular Material's, with one look and place everywhere (above; styles/tooltip.scss), so a
 * template gives only the text. No text, no tooltip. It works on disabled buttons too, to say why they are off.
 * It knows nothing about any feature.
 *
 * <button [appTooltip]="canSave ? '' : 'Nothing to save'" [disabled]="!canSave">Save</button>
 *
 * Do not put one inside another: unlike the browser's title, both would open.
 * For text that needs a tooltip only when it is cut, use appFullTextTitle.
 */
@Directive({
  selector: '[appTooltip]',
  hostDirectives: [{ directive: MatTooltip, inputs: ['matTooltip: appTooltip'] }]
})
export class TooltipDirective {
  constructor() {
    const tooltip = inject(MatTooltip);
    tooltip.tooltipClass = 'app-tooltip';
    tooltip.position = 'above';
  }
}
