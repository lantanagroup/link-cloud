import {createContext, useContext, useId, useLayoutEffect, useRef, useSyncExternalStore} from 'react';
import type {CSSProperties, ReactNode} from 'react';
import {useTranslation} from 'react-i18next';
import {Button, Icon} from '../fields';
import {BUTTON_SIZE, BUTTON_VARIANT, FIELD_NOTE_ICON_SIZE, FINISH_ICON_SIZE, ICON_NAME} from '../shared/appConstants';
import {TaskFormLock} from './tasks/TaskFormLock';
import './TaskFooterHost.css';

/** Plain values only, so changes are cheap to detect; click handlers are read from `handlers`. */
export interface TaskFooterSnapshot {
  previousLabel: string | null;
  nextLabel: string;
  nextShortLabel?: string;
  nextDisabled: boolean;
  /** 0 shows no message. */
  remaining: number;
  /** Already translated. Names the one item left, after the count. */
  remainingDetail?: string;
  previousDisabled?: boolean;
  /** True while the task is saving. */
  busy?: boolean;
  pendingLabel: string | null;
  edited: boolean;
  doneLabel: string | null;
  /** True during a conflict: nothing here can be used until the task is reloaded. */
  locked?: boolean;
}

export interface TaskFooterHandlers {
  onPrevious: () => void;
  onNext: () => void;
  onShowIssues: () => void;
}

/** External store, so typing in a form never re-renders the footer. */
class TaskFooterStore {
  private snapshot: TaskFooterSnapshot | null = null;
  private listeners = new Set<() => void>();
  handlers: TaskFooterHandlers | null = null;
  revealed = false;

  subscribe = (listener: () => void) => {
    this.listeners.add(listener);
    return () => void this.listeners.delete(listener);
  };

  getSnapshot = () => this.snapshot;

  getRevealed = () => this.revealed;

  set(next: TaskFooterSnapshot | null) {
    this.snapshot = next;
    this.revealed &&= next !== null;
    this.notify();
  }

  reveal() {
    this.revealed = true;
    this.notify();
  }

  private notify() {
    this.listeners.forEach(listener => listener());
  }
}

const TaskFooterContext = createContext<TaskFooterStore | null>(null);

export function TaskFooterProvider({children}: {children: ReactNode}) {
  const store = useRef<TaskFooterStore>();
  store.current ??= new TaskFooterStore();
  return <TaskFooterContext.Provider value={store.current}>{children}</TaskFooterContext.Provider>;
}

function useStore(): TaskFooterStore {
  const store = useContext(TaskFooterContext);
  if (!store) {
    throw new Error('Task footer used outside TaskFooterProvider');
  }
  return store;
}

export function useTaskFooter(snapshot: TaskFooterSnapshot, handlers: TaskFooterHandlers) {
  const store = useStore();
  const {previousLabel, nextLabel, nextShortLabel, nextDisabled, remaining, remainingDetail, previousDisabled, busy, pendingLabel, edited, doneLabel, locked} =
    snapshot;

  useLayoutEffect(() => {
    store.handlers = handlers;
  });

  useLayoutEffect(() => {
    store.set({previousLabel, nextLabel, nextShortLabel, nextDisabled, remaining, remainingDetail, previousDisabled, busy, pendingLabel, edited, doneLabel, locked});
  }, [store, previousLabel, nextLabel, nextShortLabel, nextDisabled, remaining, remainingDetail, previousDisabled, busy, pendingLabel, edited, doneLabel, locked]);

  useLayoutEffect(
    () => () => {
      store.set(null);
      store.handlers = null;
    },
    [store]
  );
}

export function TaskFooterHost() {
  const store = useStore();
  const {t} = useTranslation('onboarding');
  const remainingId = useId();
  const state = useSyncExternalStore(store.subscribe, store.getSnapshot, store.getSnapshot);
  const revealed = useSyncExternalStore(store.subscribe, store.getRevealed, store.getRevealed);
  if (!state) {
    return null;
  }

  const {previousLabel, nextLabel, nextShortLabel, nextDisabled, remaining, remainingDetail, previousDisabled, busy, pendingLabel, edited, doneLabel, locked} = state;
  let status: ReactNode = null;
  if (remaining > 0) {
    status = (
      <p className="nhsn-link__task-footer-status" id={remainingId}>
        <Icon name={ICON_NAME.INFO} size={FIELD_NOTE_ICON_SIZE} />
        <span>
          {t('tasks.page.remaining', {count: remaining})}
          {remainingDetail && <span className="nhsn-link__task-footer-detail">: {remainingDetail}</span>}
        </span>
        <Button
          variant={BUTTON_VARIANT.LINK}
          size={BUTTON_SIZE.SM}
          iconRight={null}
          label={t(revealed && remaining > 1 ? 'tasks.page.nextMissing' : 'tasks.page.showMe')}
          onClick={() => {
            store.reveal();
            store.handlers?.onShowIssues();
          }}
        />
      </p>
    );
  } else if (pendingLabel) {
    status = (
      <p className="nhsn-link__task-footer-status" id={remainingId}>
        <Icon name={ICON_NAME.INFO} size={FIELD_NOTE_ICON_SIZE} />
        <span>{pendingLabel}</span>
      </p>
    );
  } else if (edited) {
    status = (
      <p className="nhsn-link__task-footer-status">
        <Icon name={ICON_NAME.EDIT} size={FIELD_NOTE_ICON_SIZE} />
        <span>{t('tasks.page.edited')}</span>
      </p>
    );
  } else if (doneLabel) {
    status = (
      <span className="nhsn-link__task-footer-status nhsn-link__task-footer-status--done">
        <Icon name={ICON_NAME.CHECK} size={FINISH_ICON_SIZE} />
        {doneLabel}
      </span>
    );
  }

  const shortLabels = {
    '--nhsn-task-footer-back': JSON.stringify(t('tasks.page.backShort')),
    '--nhsn-task-footer-next': JSON.stringify(nextShortLabel ?? t('tasks.page.nextShort'))
  } as CSSProperties;

  return (
    <div className="nhsn-link__task-footer-host">
      <TaskFormLock locked={locked === true}>
        <footer className="nhsn-link__task-footer" style={shortLabels} aria-busy={busy || undefined}>
          {previousLabel && (
            <Button
              variant={BUTTON_VARIANT.SECONDARY}
              iconLeft={ICON_NAME.ARROW_LEFT}
              iconRight={null}
              label={previousLabel}
              disabled={previousDisabled}
              onClick={() => store.handlers?.onPrevious()}
            />
          )}
          {status}
          <Button
            iconLeft={ICON_NAME.ARROW_RIGHT}
            iconRight={null}
            label={nextLabel}
            disabled={nextDisabled}
            ariaDescribedBy={remaining > 0 || pendingLabel ? remainingId : undefined}
            onClick={() => store.handlers?.onNext()}
          />
        </footer>
      </TaskFormLock>
    </div>
  );
}
