import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import bundledCommon from '../localization/bundled/common.json';
import bundledOnboarding from '../localization/bundled/onboarding.json';
import {ROUTE_ID, type RouteId} from '../routing/constants';
import {WorksheetsView} from './WorksheetsView';

const stub = vi.hoisted(() => ({getWorksheet: vi.fn(), notifyError: vi.fn(), saveBlob: vi.fn(), routeId: 'dashboard' as string, vendor: 'Epic' as string | null}));

vi.mock('../api/ApiClientContext', () => ({useApiClient: () => ({getWorksheet: stub.getWorksheet})}));
vi.mock('../notifications/NotificationProvider', () => ({useNotifications: () => ({notifyError: stub.notifyError})}));
vi.mock('../routing/RouterProvider', () => ({useRouter: () => ({route: {id: stub.routeId}})}));
vi.mock('../shared/saveBlob', () => ({saveBlob: stub.saveBlob}));
vi.mock('./useUserInfo', () => ({useUserInfo: () => ({data: {vendor: stub.vendor}})}));

const STEP_DOWNLOAD = {name: 'Download the workbook'};
const FULL_DOWNLOAD = {name: 'Download full workbook (.xlsx)'};

function renderOn(routeId: RouteId) {
  stub.routeId = routeId;
  render(<WorksheetsView />);
}

describe('WorksheetsView', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });
  beforeEach(() => {
    stub.getWorksheet.mockReset();
    stub.notifyError.mockReset();
    stub.saveBlob.mockReset();
    stub.vendor = 'Epic';
  });

  it('offers both downloads, enabled', () => {
    renderOn(ROUTE_ID.DASHBOARD);

    expect((screen.getByRole('button', STEP_DOWNLOAD) as HTMLButtonElement).disabled).toBe(false);
    expect((screen.getByRole('button', FULL_DOWNLOAD) as HTMLButtonElement).disabled).toBe(false);
  });

  it.each([
    [ROUTE_ID.SERVER, 'server-connection', 'set_up_server_connection.xlsx'],
    [ROUTE_ID.HSLOC, 'hsloc-mappings', 'HSLOC_mappings.xlsx'],
    [ROUTE_ID.ENCOUNTER, 'encounter-mappings', 'encounter_mappings.xlsx'],
    [ROUTE_ID.POI, 'patient-of-interest', 'patient_of_interest.xlsx'],
    [ROUTE_ID.DASHBOARD, 'full', 'full_worksheet.xlsx']
  ])('on the %s page, Download the workbook saves %s', async (routeId, id, fileName) => {
    const file = new Blob(['xlsx']);
    stub.getWorksheet.mockResolvedValueOnce(file);
    renderOn(routeId);

    await userEvent.click(screen.getByRole('button', STEP_DOWNLOAD));

    expect(stub.getWorksheet).toHaveBeenCalledWith(id, i18n.language);
    expect(stub.saveBlob).toHaveBeenCalledWith(file, fileName);
  });

  it('saves the full worksheet from any page', async () => {
    const file = new Blob(['xlsx']);
    stub.getWorksheet.mockResolvedValueOnce(file);
    renderOn(ROUTE_ID.HSLOC);

    await userEvent.click(screen.getByRole('button', FULL_DOWNLOAD));

    expect(stub.getWorksheet).toHaveBeenCalledWith('full', i18n.language);
    expect(stub.saveBlob).toHaveBeenCalledWith(file, 'full_worksheet.xlsx');
  });

  it('before a vendor is chosen, locks the full workbook and says why', () => {
    stub.vendor = null;
    renderOn(ROUTE_ID.HSLOC);

    const full = screen.getByRole('button', FULL_DOWNLOAD) as HTMLButtonElement;
    expect(full.disabled).toBe(true);
    expect(full.getAttribute('aria-describedby')).toBeTruthy();
    expect(document.getElementById(full.getAttribute('aria-describedby') ?? '')?.textContent).toBe(
      'Select your EHR system and start setup to download or upload worksheets.'
    );
    expect((screen.getByRole('button', STEP_DOWNLOAD) as HTMLButtonElement).disabled).toBe(false);
  });

  it('before a vendor is chosen, locks the page download where it falls back to the full workbook', () => {
    stub.vendor = null;
    renderOn(ROUTE_ID.DASHBOARD);

    expect((screen.getByRole('button', STEP_DOWNLOAD) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole('button', FULL_DOWNLOAD) as HTMLButtonElement).disabled).toBe(true);
  });

  it('before a vendor is chosen, locks the patient-of-interest download', () => {
    stub.vendor = null;
    renderOn(ROUTE_ID.POI);

    expect((screen.getByRole('button', STEP_DOWNLOAD) as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows no lock message once a vendor is chosen', () => {
    renderOn(ROUTE_ID.DASHBOARD);

    expect(screen.queryByText('Select your EHR system and start setup to download or upload worksheets.')).toBeNull();
  });

  it('says when a download fails', async () => {
    stub.getWorksheet.mockRejectedValueOnce(new Error('down'));
    renderOn(ROUTE_ID.DASHBOARD);

    await userEvent.click(screen.getByRole('button', FULL_DOWNLOAD));

    expect(stub.notifyError).toHaveBeenCalledWith('The worksheet couldn’t be downloaded. Try again.');
    expect(stub.saveBlob).not.toHaveBeenCalled();
  });
});
