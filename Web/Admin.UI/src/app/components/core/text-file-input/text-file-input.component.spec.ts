import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { TextFileInputComponent } from './text-file-input.component';

@Component({
  imports: [TextFileInputComponent],
  template: `<app-text-file-input inputId="defn" label="Definition" accept=".yaml,.yml,.json" [sample]="sample()"
                                  [error]="error()" [(value)]="text" [(fileName)]="fileName" />`
})
class HostComponent {
  readonly text = signal('');
  readonly fileName = signal<string | null>(null);
  readonly sample = signal<string | null>('{"id":"sample"}');
  readonly error = signal<string | null>(null);
}

describe('TextFileInputComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;
  const el = () => fixture.nativeElement as HTMLElement;
  const box = () => el().querySelector('textarea') as HTMLTextAreaElement;
  const fileInput = () => el().querySelector('input[type=file]') as HTMLInputElement;
  const button = (label: string) =>
    Array.from(el().querySelectorAll('button')).find(b => b.textContent?.trim() === label) as HTMLButtonElement | undefined;
  const error = () => el().querySelector('.error')?.textContent?.trim();

  beforeEach(() => {
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    fixture.detectChanges();
  });

  /** A file whose contents are ready at once, so a test need only let pending promises settle. */
  function textFile(content: string, name: string): File {
    const file = new File([content], name);
    spyOn(file, 'text').and.resolveTo(content);
    return file;
  }

  /** Lets the read settle: a timer callback runs only after every pending promise has. */
  async function fileRead(): Promise<void> {
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
  }

  async function choose(file: File): Promise<void> {
    Object.defineProperty(fileInput(), 'files', { value: [file], configurable: true });
    fileInput().dispatchEvent(new Event('change'));
    await fileRead();
  }

  it('labels the box and passes typed text out, with no file name', () => {
    expect(el().querySelector('label')?.getAttribute('for')).toBe('defn');
    host.fileName.set('old.json');
    fixture.detectChanges();
    box().value = 'id: x';
    box().dispatchEvent(new Event('input'));
    expect(host.text()).toBe('id: x');
    expect(host.fileName()).toBeNull();
  });

  it('reads a chosen file and says which file it came from', async () => {
    await choose(textFile('{"id":"a"}', 'rubric.JSON'));
    expect(host.text()).toBe('{"id":"a"}');
    expect(host.fileName()).toBe('rubric.JSON');
    expect(box().value).toBe('{"id":"a"}');
  });

  it('refuses a file of another type, and clears that once the text changes', async () => {
    await choose(textFile('x', 'notes.txt'));
    expect(host.text()).toBe('');
    expect(error()).toBe('"notes.txt" is not a .yaml, .yml or .json file.');
    expect(box().getAttribute('aria-invalid')).toBe('true');
    expect(box().getAttribute('aria-describedby')).toBe('defn-error');

    button('Load sample data')!.click();
    fixture.detectChanges();
    expect(error()).toBeUndefined();
  });

  it('reads a dropped file', async () => {
    const file = textFile('id: dropped', 'rubric.yaml');
    const event = new DragEvent('drop', { cancelable: true });
    Object.defineProperty(event, 'dataTransfer', { value: { files: [file] } });
    box().dispatchEvent(event);
    await fileRead();
    expect(event.defaultPrevented).toBeTrue();
    expect(host.text()).toBe('id: dropped');
    expect(host.fileName()).toBe('rubric.yaml');
  });

  it('fills in the sample and clears, and has no sample link without one', () => {
    button('Load sample data')!.click();
    expect(host.text()).toBe('{"id":"sample"}');
    fixture.detectChanges();
    button('Clear')!.click();
    expect(host.text()).toBe('');
    fixture.detectChanges();
    expect(button('Clear')!.disabled).toBeTrue();

    host.sample.set(null);
    fixture.detectChanges();
    expect(button('Load sample data')).toBeUndefined();
  });

  it('checks only the extensions in accept, not its MIME types, and takes other words', async () => {
    const own = TestBed.createComponent(TextFileInputComponent);
    own.componentRef.setInput('inputId', 'sample');
    own.componentRef.setInput('label', 'Sample');
    own.componentRef.setInput('accept', '.json,application/json');
    own.componentRef.setInput('texts', { upload: 'Choose a file', wrongFile: (name: string, types: string) => `${name}: ${types} only` });
    own.detectChanges();
    const input = (own.nativeElement as HTMLElement).querySelector('input[type=file]') as HTMLInputElement;
    const pick = async (file: File) => {
      Object.defineProperty(input, 'files', { value: [file], configurable: true });
      input.dispatchEvent(new Event('change'));
      await new Promise(resolve => setTimeout(resolve));
      own.detectChanges();
    };

    await pick(textFile('{}', 'bundle.json'));
    expect(own.componentInstance.value()).toBe('{}');
    await pick(textFile('<x/>', 'bundle.xml'));
    expect((own.nativeElement as HTMLElement).querySelector('.error')?.textContent?.trim()).toBe('bundle.xml: .json only');
    expect((own.nativeElement as HTMLElement).textContent).toContain('Choose a file');
  });

  it('shows the page\'s message', () => {
    host.error.set('The definition could not be read');
    fixture.detectChanges();
    expect(error()).toBe('The definition could not be read');
    expect(el().querySelector('.error')?.getAttribute('role')).toBe('alert');
  });
});
