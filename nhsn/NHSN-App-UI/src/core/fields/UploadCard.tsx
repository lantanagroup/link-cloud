import {LuArrowUpToLine} from 'react-icons/lu';
import {Alert} from './Alert';
import {Button} from './Button';
import {UPLOAD_RESULT_TONE} from '../shared/appConstants';

export type UploadResult = 'success' | 'partial' | 'failure';

export type UploadCardProps = {
  /** Already translated. */
  title: string;
  /** Already translated. */
  body: string;
  /** Already translated. */
  buttonLabel: string;
  uploading?: boolean;
  /** Already translated. Replaces the button label while `uploading`. */
  uploadingLabel?: string;
  onUpload?: () => void;
} & (
  | {result?: null; resultTitle?: undefined; resultBody?: undefined; resultItems?: undefined}
  | {
      result: UploadResult;
      /** Already translated. */
      resultTitle: string;
      /** Already translated. */
      resultBody?: string;
      /** Already translated, one per row, for the values a partial result did not apply. */
      resultItems?: string[];
    }
);


export function UploadCard({
  title,
  body,
  buttonLabel,
  uploading = false,
  uploadingLabel,
  onUpload,
  result,
  resultTitle,
  resultBody,
  resultItems
}: UploadCardProps) {
  return (
    <div className="nhsn-link__ds-upload-card">
      <div className="nhsn-link__ds-upload-card-panel">
        <div className="nhsn-link__ds-upload-card-text">
          <span className="nhsn-link__ds-upload-card-title">{title}</span>
          <span className="nhsn-link__ds-upload-card-body">{body}</span>
        </div>
        <Button
          variant="outline"
          size="md"
          label={buttonLabel}
          iconRight={LuArrowUpToLine}
          loading={uploading}
          loadingLabel={uploadingLabel}
          onClick={onUpload}
        />
      </div>
      {result && resultTitle !== undefined && (
        <Alert tone={UPLOAD_RESULT_TONE[result]} title={resultTitle} body={resultBody} items={resultItems} />
      )}
    </div>
  );
}
