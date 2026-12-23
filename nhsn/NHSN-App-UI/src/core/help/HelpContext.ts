import {createContext, useContext} from 'react';
import type {HelpContextValue} from './types';

export const HelpContext = createContext<HelpContextValue | null>(null);

/** Opens and closes the Help panel from anywhere under `HelpProvider`. */
export function useHelp(): HelpContextValue {
  const value = useContext(HelpContext);
  if (!value) {
    throw new Error('useHelp used outside HelpProvider');
  }
  return value;
}
