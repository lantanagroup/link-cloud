import {APP_ROOT_SELECTOR, KEEPS_SCROLL_SELECTOR} from './constants';

export function scrollToTop(inside: Element | null): void {
  const root = inside?.closest(APP_ROOT_SELECTOR);
  if (!root) {
    return;
  }
  [root, ...root.querySelectorAll('*')].forEach(element => {
    if (element.scrollTop > 0 && !element.closest(KEEPS_SCROLL_SELECTOR)) {
      element.scrollTop = 0;
    }
  });
  if (root.getBoundingClientRect().top < 0) {
    root.scrollIntoView();
  }
}
