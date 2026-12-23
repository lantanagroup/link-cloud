import {createContext, useContext, useMemo, useState} from 'react';
import type {ReactNode} from 'react';

export interface SaveStatus {
  savedAt: Date | null;
  markSaved: () => void;
}

const SaveStatusContext = createContext<SaveStatus>({savedAt: null, markSaved: () => undefined});

export function SaveStatusProvider({children}: {children: ReactNode}) {
  const [savedAt, setSavedAt] = useState<Date | null>(null);
  const value = useMemo<SaveStatus>(() => ({savedAt, markSaved: () => setSavedAt(new Date())}), [savedAt]);
  return <SaveStatusContext.Provider value={value}>{children}</SaveStatusContext.Provider>;
}

export function useSaveStatus(): SaveStatus {
  return useContext(SaveStatusContext);
}
