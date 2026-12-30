import {useEffect, useState} from 'react';
import {OPTION_KEY, type Option} from '../shared/appConstants';

interface HighlightedChoice {
  container: HTMLElement | null;
  marker: string;
  items: Option[];
  onChoose: (option: Option | null) => void;
}

export function useHighlightedChoice({container, marker, items, onChoose}: HighlightedChoice) {
  const [highlighted, setHighlighted] = useState<Option | null>(null);
  const choose = (option: Option | null) => {
    setHighlighted(null);
    onChoose(option);
  };

  useEffect(() => {
    if (!container || !highlighted) {
      return;
    }
    const handleClick = (event: Event) => {
      const item = (event.target as HTMLElement).closest?.(`.${marker} .k-list-item`);
      const index = item?.parentElement ? Array.from(item.parentElement.children).indexOf(item) : -1;
      if (index >= 0 && items[index]?.[OPTION_KEY] === highlighted[OPTION_KEY]) {
        choose(highlighted);
      }
    };
    container.addEventListener('click', handleClick, true);
    return () => container.removeEventListener('click', handleClick, true);
  });

  return {highlighted, setHighlighted, choose};
}
