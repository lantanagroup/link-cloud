import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import bundledCommon from '../../localization/bundled/common.json';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {WORKSHEET_DOWNLOAD} from '../../shared/appConstants';
import {TaskWorksheetActions} from './TaskWorksheetActions';

const stub = vi.hoisted(() => ({getWorksheet: vi.fn(), notifyError: vi.fn(), saveBlob: vi.fn()}));

vi.mock('../../api/ApiClientContext', () => ({useApiClient: () => ({getWorksheet: stub.getWorksheet})}));
vi.mock('../../notifications/NotificationProvider', () => ({useNotifications: () => ({notifyError: stub.notifyError})}));
vi.mock('../../shared/saveBlob', () => ({saveBlob: stub.saveBlob}));

describe('TaskWorksheetActions', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });
  beforeEach(() => {
    Object.values(stub).forEach(mock => mock.mockReset());
  });

  it.each([
    ['server', WORKSHEET_DOWNLOAD.SERVER, 'server-connection', 'set_up_server_connection.xlsx'],
    ['HSLOC', WORKSHEET_DOWNLOAD.HSLOC, 'hsloc-mappings', 'HSLOC_mappings.xlsx'],
    ['encounter', WORKSHEET_DOWNLOAD.ENCOUNTER, 'encounter-mappings', 'encounter_mappings.xlsx'],
    ['patient of interest', WORKSHEET_DOWNLOAD.PATIENT_OF_INTEREST, 'patient-of-interest', 'patient_of_interest.xlsx'],
    ['facility identity', WORKSHEET_DOWNLOAD.FACILITY_IDENTITY, 'facility-identity', 'facility_identity.xlsx']
  ])('downloads the %s worksheet in the user’s language', async (_, worksheet, id, fileName) => {
    const file = new Blob(['xlsx']);
    stub.getWorksheet.mockResolvedValueOnce(file);
    render(<TaskWorksheetActions worksheet={worksheet} />);

    await userEvent.click(screen.getByRole('button', {name: 'Download worksheet'}));

    expect(stub.getWorksheet).toHaveBeenCalledWith(id, i18n.language);
    expect(stub.saveBlob).toHaveBeenCalledWith(file, fileName);
  });

  it('saves the worksheet under its name in the user’s language', async () => {
    const file = new Blob(['xlsx']);
    stub.getWorksheet.mockResolvedValueOnce(file);
    i18n.addResourceBundle('es', 'onboarding', {tasks: {page: {downloadWorksheet: 'Descargar hoja de trabajo', worksheetFile: {hsloc: 'mapeo_HSLOC.xlsx'}}}}, true, true);
    const previous = i18n.language;
    await i18n.changeLanguage('es');
    try {
      render(<TaskWorksheetActions worksheet={WORKSHEET_DOWNLOAD.HSLOC} />);

      await userEvent.click(screen.getByRole('button', {name: 'Descargar hoja de trabajo'}));

      expect(stub.getWorksheet).toHaveBeenCalledWith('hsloc-mappings', 'es');
      expect(stub.saveBlob).toHaveBeenCalledWith(file, 'mapeo_HSLOC.xlsx');
    } finally {
      await i18n.changeLanguage(previous);
    }
  });

  it('says when the worksheet could not be downloaded', async () => {
    stub.getWorksheet.mockRejectedValueOnce(new Error('down'));
    render(<TaskWorksheetActions worksheet={WORKSHEET_DOWNLOAD.SERVER} />);

    await userEvent.click(screen.getByRole('button', {name: 'Download worksheet'}));

    expect(stub.notifyError).toHaveBeenCalledWith('The worksheet couldn’t be downloaded. Try again.');
    expect(stub.saveBlob).not.toHaveBeenCalled();
  });

  it('hands Upload worksheet to the step', async () => {
    const onUpload = vi.fn();
    render(<TaskWorksheetActions worksheet={WORKSHEET_DOWNLOAD.SERVER} onUpload={onUpload} />);

    await userEvent.click(screen.getByRole('button', {name: 'Upload worksheet'}));

    expect(onUpload).toHaveBeenCalledTimes(1);
  });
});
