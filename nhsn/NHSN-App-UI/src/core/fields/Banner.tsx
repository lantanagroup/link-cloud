import {MessageContainer} from '@nhsn/nhsn-react-core';
import {LuCircleCheck} from 'react-icons/lu';

export interface BannerProps {
  /** Already translated. */
  message: string;
  /** Already translated. Omit for a banner with no action. */
  actionLabel?: string;
  onAction?: () => void;
}

export function Banner({message, actionLabel, onAction}: BannerProps) {
  return (
    <div role="status" className="nhsn-link__ds-core-message">
      <MessageContainer type="success" className="nhsn-link__ds-banner">
        <span className="nhsn-link__ds-banner-message">
          <LuCircleCheck size={20} className="nhsn-link__ds-banner-icon" aria-hidden="true" focusable="false" />
          {message}
        </span>
        {actionLabel && (
          <button type="button" className="nhsn-link__ds-banner-action" onClick={() => onAction?.()}>
            {actionLabel}
          </button>
        )}
      </MessageContainer>
    </div>
  );
}
