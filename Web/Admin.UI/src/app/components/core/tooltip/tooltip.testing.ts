import { getDebugNode } from '@angular/core';
import { MatTooltip } from '@angular/material/tooltip';

/** For specs: the tooltip text of an element with appTooltip or appFullTextTitle; '' when it shows none. */
export function tooltipOf(element: Element): string {
  return getDebugNode(element)!.injector.get(MatTooltip).message;
}
