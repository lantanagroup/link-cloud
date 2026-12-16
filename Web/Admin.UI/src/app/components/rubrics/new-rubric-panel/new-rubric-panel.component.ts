import { Component, ViewEncapsulation, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';

import { IRubricDefinition, IRubricSummary, IRubricValidationResult } from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { SidePanelComponent } from '../../core/side-panel/side-panel.component';
import { EDITOR_DEFINITION_STATE, EDITOR_NOTICE_STATE } from '../rubric-editor/rubric-editor-state';

/** The definition "Load sample data" fills in: one check in each of three dimensions. */
export const SAMPLE_DEFINITION: IRubricDefinition = {
  id: 'bundle-all-dimensions-v1',
  semver: '1.2.0',
  title: 'All-dimensions demo rubric',
  owner: 'qa',
  dimensions: ['CONFORMANCE', 'COMPLETENESS', 'TERMINOLOGY'],
  applicableContext: { fhirResources: ['Patient', 'Observation'], workflowTags: ['nhsn-dqm'] },
  scoringPolicy: { type: 'piqi-dimension-scorecard', rollup: 'worst-of' },
  checks: [
    { id: 'conf-patient', type: 'FHIR_CONFORMANCE', dimension: 'CONFORMANCE', severityOverride: 'ERROR', ordinal: 0,
      parameters: { profiles: ['http://hl7.org/fhir/us/core/StructureDefinition/us-core-patient'] } },
    { id: 'patient-name-present', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', ordinal: 1,
      parameters: { expression: 'Patient.name.exists()', failureMessage: 'Patient has no name', code: 'PT-NAME-001' } },
    { id: 'gender-vs', type: 'VALUESET', dimension: 'TERMINOLOGY', severityOverride: 'ERROR', ordinal: 2, enabled: true,
      parameters: { path: 'Patient.gender', valueSet: 'http://hl7.org/fhir/ValueSet/administrative-gender' } }
  ]
};

/**
 * Where an imported definition opens, or why it cannot: a version already saved is changed from its own page,
 * so only a new rubric or a new version of one opens in the editor. Problems with the definition itself do not
 * stop it; the editor shows them.
 */
export function importTarget(result: IRubricValidationResult): { path: string[] } | { error: string } {
  const definition = result.definition;
  if (!definition) {
    return { error: result.errors.length ? result.errors.join('; ') : 'This could not be read as a rubric definition.' };
  }
  const { id, semver } = definition;
  if (result.existingStatus === 'DRAFT') {
    return { error: `Version ${semver} of ${id} already exists as a draft. Open that draft to change it.` };
  }
  if (result.existingStatus) {
    return { error: `Version ${semver} of ${id} is ${result.existingStatus.toLowerCase()} and cannot be changed. Use a new version number.` };
  }
  return { path: result.rubricExists ? ['/rubrics', id, 'versions', 'new'] : ['/rubrics', '-', 'new'] };
}

/**
 * The "New rubric" side panel: start new, copy an existing rubric, or import a file. It saves nothing: start new
 * opens the new-rubric editor straight away, an import opens there once the service has read it, and a copy is
 * asked for through `copy`, which opens the most recently updated rubric's latest version in that editor,
 * where another can be chosen.
 */
@Component({
  selector: 'app-new-rubric-panel',
  imports: [FormsModule, SidePanelComponent],
  templateUrl: './new-rubric-panel.component.html',
  // Styled by styles/rubric-list.scss, loaded once for the application.
  encapsulation: ViewEncapsulation.None
})
export class NewRubricPanelComponent {
  /** Every rubric: the ones to copy from. */
  readonly rubrics = input.required<IRubricSummary[]>();
  readonly closed = output<void>();
  /** The rubric to copy; its latest version opens in the editor under a free id. */
  readonly copy = output<IRubricSummary>();

  /** The import screen is open; otherwise the panel offers the ways to start. */
  importOpen = false;

  /** The definition to import, as YAML or JSON, and the file it came from. */
  importText = '';
  fileName: string | null = null;
  importing = false;
  importError: string | null = null;
  /** A file is being dragged over the definition box. */
  dropping = false;

  constructor(private router: Router, private rubricService: RubricService) {
  }

  startNew(): void {
    void this.router.navigate(['/rubrics', '-', 'new']);
  }

  /** Copies the most recently updated rubric; the editor offers the others. */
  copyExisting(): void {
    const source = this.rubrics()[0];
    if (source) {
      this.copy.emit(source);
    }
  }

  onFileChosen(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    // Cleared so choosing the same file again, after changing it on disk, is noticed.
    input.value = '';
    void this.readFile(file);
  }

  /** A dropped file is read in; dropped text is left to the box, which inserts it. */
  onFileDropped(event: DragEvent): void {
    this.dropping = false;
    const file = event.dataTransfer?.files?.[0];
    if (file) {
      event.preventDefault();
      void this.readFile(file);
    }
  }

  loadSample(): void {
    this.importText = JSON.stringify(SAMPLE_DEFINITION, null, 2);
    this.fileName = null;
    this.importError = null;
  }

  private async readFile(file: File | undefined): Promise<void> {
    if (!file) {
      return;
    }
    if (!/\.(ya?ml|json)$/i.test(file.name)) {
      this.importError = `"${file.name}" is not a .yaml, .yml or .json file.`;
      return;
    }
    try {
      this.importText = await file.text();
      this.fileName = file.name;
      this.importError = null;
    } catch {
      this.importError = `"${file.name}" could not be read.`;
    }
  }

  clearImport(): void {
    this.importText = '';
    this.fileName = null;
    this.importError = null;
  }

  /** Has the service read the text, then opens it unsaved in the editor, which shows any problems with it. */
  importDefinition(): void {
    const text = this.importText.trim();
    if (this.importing) {
      return;
    }
    if (!text) {
      this.importError = 'Paste a rubric definition first.';
      return;
    }
    // The file's name says what it is when there is one; otherwise JSON starts with a brace and YAML does not.
    const format = this.fileName ? (/\.json$/i.test(this.fileName) ? 'json' : 'yaml') : (text.startsWith('{') ? 'json' : 'yaml');
    this.importing = true;
    this.importError = null;
    this.rubricService.validateText(text, format).subscribe({
      next: result => {
        this.importing = false;
        const target = importTarget(result);
        if ('error' in target) {
          this.importError = target.error;
          return;
        }
        const { id, semver } = result.definition!;
        void this.router.navigate(target.path, { state: {
          [EDITOR_DEFINITION_STATE]: result.definition,
          [EDITOR_NOTICE_STATE]: `Imported ${id} v${semver}. Review it, then save it as a draft.`
        } });
      },
      error: (error: RubricApiError) => {
        this.importing = false;
        this.importError = error.message;
      }
    });
  }
}
