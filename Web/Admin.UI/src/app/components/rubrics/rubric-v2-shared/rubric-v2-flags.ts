import { inject, InjectionToken } from '@angular/core';

import { AppConfigService } from '../../../services/app-config.service';

/** The switches of the V2 rubric screens, read once from `rubricsV2` in app.config.json. */
export interface RubricV2Flags {
  /** Offer the numeric scoring types and check weights (not supported by the Validation service yet). */
  numericScoring: boolean;
}

export const RUBRIC_V2_FLAGS = new InjectionToken<RubricV2Flags>('RUBRIC_V2_FLAGS', {
  providedIn: 'root',
  factory: () => {
    const config = inject(AppConfigService).config?.rubricsV2;
    return { numericScoring: config?.numericScoring === true };
  }
});
