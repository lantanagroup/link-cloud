import { booleanAttribute, ChangeDetectionStrategy, Component, computed, input, model, signal } from '@angular/core';

/** The box's own words; a page passes any it wants said differently. */
export interface TextFileInputText {
  upload: string;
  or: string;
  sample: string;
  clear: string;
  /** A file of a type not offered; `types` lists the ones that are (".yaml, .yml or .json"). */
  wrongFile: (name: string, types: string) => string;
  unreadable: (name: string) => string;
}

export const TEXT_FILE_INPUT_TEXT: TextFileInputText = {
  upload: 'Upload file',
  or: 'or',
  sample: 'Load sample data',
  clear: 'Clear',
  wrongFile: (name, types) => `"${name}" is not a ${types} file.`,
  unreadable: name => `"${name}" could not be read.`
};

/**
 * A box for text people paste, or bring in from a file: Upload file, drag and drop onto the box, an optional
 * "Load sample data", and Clear. It only gathers the text; what the text means is the page's business.
 *
 * <app-text-file-input inputId="import-text" label="Definition" accept=".yaml,.yml,.json"
 *                      [(value)]="text" [(fileName)]="fileName" [sample]="sampleText" [error]="error" />
 *
 * `fileName` is the file the text came from, cleared as soon as the text is typed over, so a page can tell a
 * YAML file from a JSON one by its name. A file of the wrong type, or one that cannot be read, is reported in the
 * box's own error line; `error` is the page's message, shown in its place. `texts` changes any of its words.
 * Height, colours and font: the --text-file-input-* custom properties (see the stylesheet).
 */
@Component({
  selector: 'app-text-file-input',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <label [for]="inputId()" class="label" [class.cdk-visually-hidden]="hideLabel()">{{ label() }}</label>
    <textarea #box class="box" spellcheck="false" [id]="inputId()" [placeholder]="placeholder()" [value]="value()"
              [class.drag-over]="dragOver()" [attr.aria-invalid]="shownError() ? true : null"
              [attr.aria-describedby]="shownError() ? errorId() : null"
              (input)="set(box.value)"
              (dragover)="$event.preventDefault(); dragOver.set(true)" (dragleave)="dragOver.set(false)"
              (drop)="drop($event)"></textarea>
    @if (shownError(); as message) { <p class="error" role="alert" [id]="errorId()">{{ message }}</p> }

    <div class="actions">
      <button type="button" class="upload" (click)="file.click()">
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="17 8 12 3 7 8"/><line x1="12" y1="3" x2="12" y2="15"/></svg>
        {{ words().upload }}
      </button>
      <input #file type="file" hidden [accept]="accept()" (change)="pick(file)">
      @if (sample(); as sampleText) {
        <span class="or">{{ words().or }}</span>
        <button type="button" class="sample" (click)="set(sampleText)">{{ words().sample }}</button>
      }
      <button type="button" class="clear" [disabled]="!value()" (click)="set('')">{{ words().clear }}</button>
    </div>
  `,
  styleUrl: './text-file-input.component.scss'
})
export class TextFileInputComponent {
  readonly value = model('');
  readonly fileName = model<string | null>(null);
  readonly inputId = input.required<string>();
  readonly label = input.required<string>();
  readonly hideLabel = input(false, { transform: booleanAttribute });
  readonly placeholder = input('');
  /** The file types offered and accepted, as the file input's accept attribute: '.yaml,.yml,.json'. */
  readonly accept = input.required<string>();
  /** Text "Load sample data" fills in; without it there is no such link. */
  readonly sample = input<string | null>(null);
  readonly texts = input<Partial<TextFileInputText>>({});
  /** The page's message about the text, such as why it could not be used. */
  readonly error = input<string | null>(null);

  protected readonly dragOver = signal(false);
  private readonly fileError = signal<string | null>(null);
  protected readonly shownError = computed(() => this.error() || this.fileError());
  protected readonly errorId = computed(() => `${this.inputId()}-error`);

  protected readonly words = computed<TextFileInputText>(() => ({ ...TEXT_FILE_INPUT_TEXT, ...this.texts() }));
  /** The extensions in accept (".json"); MIME types there (application/json) are for the browser's picker only. */
  private readonly extensions = computed(() =>
    this.accept().split(',').map(type => type.trim().toLowerCase()).filter(type => type.startsWith('.')));

  /** Text typed, a sample or Clear: it no longer comes from a file. */
  protected set(text: string, fileName: string | null = null): void {
    this.fileError.set(null);
    this.fileName.set(fileName);
    this.value.set(text);
  }

  protected pick(input: HTMLInputElement): void {
    const file = input.files?.[0];
    // cleared so choosing the same file again, after changing it on disk, is noticed
    input.value = '';
    if (file) {
      void this.read(file);
    }
  }

  /** A dropped file is read in; dropped text is left to the box, which inserts it. */
  protected drop(event: DragEvent): void {
    this.dragOver.set(false);
    const file = event.dataTransfer?.files?.[0];
    if (file) {
      event.preventDefault();
      void this.read(file);
    }
  }

  private async read(file: File): Promise<void> {
    const name = file.name.toLowerCase();
    const extensions = this.extensions();
    if (extensions.length && !extensions.some(extension => name.endsWith(extension))) {
      this.fileError.set(this.words().wrongFile(file.name, listed(extensions)));
      return;
    }
    try {
      this.set(await file.text(), file.name);
    } catch {
      this.fileError.set(this.words().unreadable(file.name));
    }
  }
}

/** ".yaml, .yml or .json" */
function listed(items: string[]): string {
  return items.length < 2 ? items.join('') : `${items.slice(0, -1).join(', ')} or ${items[items.length - 1]}`;
}
