import {useEffect, useRef, useState, type RefObject} from 'react';

const FIELDS = 'input:not([type="hidden"]):not([disabled]), textarea:not([disabled]), select:not([disabled]), [role="combobox"]';

/**
 * "Undo my changes" removes the banner that holds it. Call the returned function as the changes are undone: focus then goes to
 * the first field whose value was put back, or to the first field.
 */
export function useFocusAfterUndo(rootRef: RefObject<HTMLElement>): () => void {
  // By position, not element: a table rebuilds its rows when they are put back.
  const before = useRef<Array<string | undefined>>([]);
  const [request, setRequest] = useState(0);
  const fields = () => Array.from(rootRef.current?.querySelectorAll<HTMLInputElement>(FIELDS) ?? []);

  useEffect(() => {
    if (request === 0) {
      return;
    }
    const now = fields();
    (now.find((field, at) => before.current[at] !== field.value) ?? now[0])?.focus();
  }, [request]);

  return () => {
    before.current = fields().map(field => field.value);
    setRequest(count => count + 1);
  };
}
