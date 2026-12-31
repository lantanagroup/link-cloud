import { Component, ViewEncapsulation, input, output } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { Router } from '@angular/router';
import { Subject, catchError, debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';

import { IRubricCopySource, IRubricValidationResult } from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { SidePanelComponent } from '../../core/side-panel/side-panel.component';
import { TextFileInputComponent } from '../../core/text-file-input/text-file-input.component';
import { EDITOR_DEFINITION_STATE, EDITOR_ERRORS_STATE, EDITOR_NOTICE_STATE, openInEditor } from '../rubric-editor/rubric-editor-state';
import { DEFINITION_FILE_TYPES, definitionFormat, SAMPLE_DEFINITION_TEXT } from '../rubric-v2-shared/definition-file';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';

/** Characters typed before the copy screen searches for rubrics. */
const MIN_SEARCH_LENGTH = 3;

/**
 * Where an imported definition opens, or why it cannot: import only creates a rubric, so an id that already exists is
 * refused, whatever the version (a new version is made from that rubric's own page). Problems with the definition
 * itself do not stop it; the editor shows them.
 */
export function importTarget(result: IRubricValidationResult): { path: string[] } | { error: string } {
  const definition = result.definition;
  if (!definition) {
    return { error: result.errors.length ? result.errors.join('; ') : RUBRIC_V2_TEXT.newRubric.unreadable };
  }
  // $validate looks the id up on both its valid and invalid paths; a saved version means the rubric exists too
  if (result.rubricExists || result.existingStatus) {
    return { error: RUBRIC_V2_TEXT.newRubric.rubricExists(definition.id) };
  }
  return { path: ['/rubrics-v2', '-', 'new'] };
}

/**
 * The "New rubric" side panel: start new, copy an existing rubric, or import a file. It saves nothing: start new
 * opens the new-rubric editor straight away, an import opens there once the service has read it, and a copy
 * opens there, with its id left blank to fill in, once a rubric and a version are chosen.
 */
@Component({
  selector: 'app-new-rubric-panel',
  imports: [FormsModule, MatAutocompleteModule, SidePanelComponent, TextFileInputComponent],
  templateUrl: './new-rubric-panel.component.html',
  // Styled by styles/rubric-list.scss, loaded once for the application.
  encapsulation: ViewEncapsulation.None
})
export class NewRubricPanelComponent {
  /** There is at least one rubric to copy. */
  readonly canCopy = input(true);
  readonly closed = output<void>();

  /** The import screen is open; otherwise the panel offers the ways to start. */
  importOpen = false;

  /** The definition to import, as YAML or JSON, and the file it came from. */
  importText = '';
  fileName: string | null = null;
  importing = false;
  importError: string | null = null;
  readonly definitionFileTypes = DEFINITION_FILE_TYPES;
  readonly sampleDefinition = SAMPLE_DEFINITION_TEXT;
  readonly definitionBoxText = RUBRIC_V2_TEXT.definitionBox;
  protected readonly text = RUBRIC_V2_TEXT.newRubric;

  /** The copy screen is open: search for a rubric and pick it, then pick a version. */
  copyOpen = false;
  copySearch = '';
  copySources: IRubricCopySource[] = [];
  searchingSources = false;
  copySource: IRubricCopySource | null = null;
  copyVersion = '';
  readonly noDescription = RUBRIC_V2_TEXT.noDescription;
  copying = false;
  copyError: string | null = null;
  private readonly searchTerms = new Subject<string>();

  constructor(private router: Router, private rubricService: RubricService) {
    this.searchTerms.pipe(
      debounceTime(300),
      map(term => term.trim()),
      distinctUntilChanged(),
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

  startNew(): void {
    void this.router.navigate(['/rubrics-v2', '-', 'new']);
  }

  /**
   * The field's text changed, typed or picked from the list: it is the rubric chosen only when it is one found. A rubric
   * found already carries its versions, so picking it (or typing its whole id) asks the API nothing more.
   */
  searchSources(term: string): void {
    const found = this.copySources.find(source => source.rubricId === term.trim()) ?? null;
    this.chooseSource(found);
    this.copyError = null;
    if (!found) {
      this.searchTerms.next(term);
    }
  }

  /** Picks the rubric to copy, and its only version when it has just one. */
  chooseSource(source: IRubricCopySource | null): void {
    this.copySource = source;
    this.copyVersion = source?.versions.length === 1 ? source.versions[0].semver : '';
  }

  /** The chosen version's description, as the id search gave it. */
  get copyDescription(): string | undefined {
    return this.copySource?.versions.find(version => version.semver === this.copyVersion)?.description;
  }

  /** Loads the chosen version and opens it, unsaved, in the new-rubric editor with the id left blank to fill in. */
  copyDefinition(): void {
    if (this.copying || !this.copySource || !this.copyVersion) {
      return;
    }
    const { rubricId } = this.copySource, semver = this.copyVersion;
    this.copying = true;
    this.copyError = null;
    this.rubricService.getVersion(rubricId, semver).subscribe({
      next: detail => {
        this.copying = false;
        if (!detail.definition) {
          this.copyError = this.text.definitionUnreadable;
          return;
        }
        void openInEditor(this.router, { ...detail.definition, id: '', semver: '1.0.0' },
          this.text.copyNotice(rubricId, semver), rubricId);
      },
      error: (error: RubricApiError) => {
        this.copying = false;
        this.copyError = error.message;
      }
    });
  }

  /** Has the service read the text, then opens it unsaved in the editor, which shows any problems with it. */
  importDefinition(): void {
    const text = this.importText.trim();
    if (this.importing) {
      return;
    }
    if (!text) {
      this.importError = this.text.pasteFirst;
      return;
    }
    this.importing = true;
    this.importError = null;
    this.rubricService.validateText(text, definitionFormat(text, this.fileName)).subscribe({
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
          [EDITOR_NOTICE_STATE]: this.text.importNotice(id, semver),
          // what $validate found (a decimal threshold, say) shows on its fields at once, not only at Save draft
          [EDITOR_ERRORS_STATE]: result.valid ? [] : result.errors
        } });
      },
      error: (error: RubricApiError) => {
        this.importing = false;
        this.importError = error.message;
      }
    });
  }
}
