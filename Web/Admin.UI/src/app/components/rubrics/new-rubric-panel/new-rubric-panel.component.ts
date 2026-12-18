import { Component, ViewEncapsulation, input, output } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Subject, catchError, debounceTime, distinctUntilChanged, map, of, switchMap, tap } from 'rxjs';

import { IRubricCopySource, IRubricDefinition, IRubricSummary, IRubricValidationResult } from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { SidePanelComponent } from '../../core/side-panel/side-panel.component';
import { EDITOR_DEFINITION_STATE, EDITOR_NOTICE_STATE, openInEditor } from '../rubric-editor/rubric-editor-state';

/** Characters typed before the copy screen searches for rubrics. */
const MIN_SEARCH_LENGTH = 3;

/** The rubric id a name gives: lower case, with every run of other characters made one hyphen. */
export function rubricIdFrom(name: string): string {
  return name.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
}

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
  // a new version of an existing rubric opens the same way: the V2 editor saves whatever id and version it holds
  return { path: ['/rubrics-v2', '-', 'new'] };
}

/**
 * The "New rubric" side panel: start new, copy an existing rubric, or import a file. It saves nothing: start new
 * opens the new-rubric editor straight away, an import opens there once the service has read it, and a copy
 * opens there once a rubric, a version and a name for the new rubric are chosen.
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

  /** The import screen is open; otherwise the panel offers the ways to start. */
  importOpen = false;

  /** The definition to import, as YAML or JSON, and the file it came from. */
  importText = '';
  fileName: string | null = null;
  importing = false;
  importError: string | null = null;
  /** A file is being dragged over the definition box. */
  dropping = false;

  /** The copy screen is open: search for a rubric, pick a version and name the copy. */
  copyOpen = false;
  copySearch = '';
  copySources: IRubricCopySource[] = [];
  searchingSources = false;
  copySource: IRubricCopySource | null = null;
  copyVersion = '';
  copyName = '';
  copying = false;
  copyError: string | null = null;
  private readonly searchTerms = new Subject<string>();

  constructor(private router: Router, private rubricService: RubricService) {
    this.searchTerms.pipe(
      debounceTime(300),
      map(term => term.trim()),
      distinctUntilChanged(),
      tap(() => { this.copySource = null; this.copyVersion = ''; this.copyError = null; }),
      switchMap(term => {
        if (term.length < MIN_SEARCH_LENGTH) {
          return of([]);
        }
        this.searchingSources = true;
        return this.rubricService.searchCopySources(term).pipe(catchError((error: RubricApiError) => {
          this.copyError = error.message;
          return of([]);
        }));
      }),
      takeUntilDestroyed()
    ).subscribe(sources => {
      this.searchingSources = false;
      this.copySources = sources;
    });
  }

  readonly minSearchLength = MIN_SEARCH_LENGTH;
  readonly rubricIdFrom = rubricIdFrom;

  startNew(): void {
    void this.router.navigate(['/rubrics-v2', '-', 'new']);
  }

  searchSources(term: string): void {
    this.searchTerms.next(term);
  }

  /** Picks the rubric to copy, and its only version when it has just one. */
  chooseSource(source: IRubricCopySource | null): void {
    this.copySource = source;
    this.copyVersion = source?.versions.length === 1 ? source.versions[0] : '';
  }

  /** Loads the chosen version and opens it, unsaved, in the new-rubric editor under the given name. */
  copyDefinition(): void {
    const name = this.copyName.trim();
    const id = rubricIdFrom(name);
    if (this.copying || !this.copySource || !this.copyVersion) {
      return;
    }
    if (!id) {
      this.copyError = 'Enter a name for the new rubric.';
      return;
    }
    const { rubricId } = this.copySource, semver = this.copyVersion;
    this.copying = true;
    this.copyError = null;
    this.rubricService.getVersion(rubricId, semver).subscribe({
      next: detail => {
        this.copying = false;
        if (!detail.definition) {
          this.copyError = 'This version\'s definition could not be read.';
          return;
        }
        void openInEditor(this.router, { ...detail.definition, id, title: name, semver: '1.0.0' },
          `Copy of ${rubricId} v${semver}. Check the id, then save.`, rubricId);
      },
      error: (error: RubricApiError) => {
        this.copying = false;
        this.copyError = error.message;
      }
    });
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
