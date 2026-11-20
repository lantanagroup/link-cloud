import { FacilityViewComponent } from './facility-view.component';
import { IFacilityConfigModel } from 'src/app/interfaces/tenant/facility-config-model.interface';

// The page needs a dozen services to construct, and the label is a pure function of the loaded facility,
// so it is exercised on a bare instance.
describe('FacilityViewComponent facilityLabel', () => {
  const facility: IFacilityConfigModel = {
    facilityId: '17150-hfhs',
    facilityName: 'Henry Ford Hospital',
    nhsnOrgId: '17150',
    timeZone: 'America/Detroit',
    scheduledReports: { daily: [], monthly: [], weekly: [] }
  };

  function withFacility(config: IFacilityConfigModel | undefined): FacilityViewComponent {
    const component = Object.create(FacilityViewComponent.prototype) as FacilityViewComponent;
    component.facilityConfig = config;
    return component;
  }

  it('shows the NHSN Org ID and name when the org id is set', () => {
    expect(withFacility(facility).facilityLabel('17150-hfhs')).toBe('17150 / Henry Ford Hospital');
  });

  it('shows the facility id when the org id is not set', () => {
    expect(withFacility({ ...facility, nhsnOrgId: null }).facilityLabel('17150-hfhs')).toBe('17150-hfhs');
  });

  it('shows the org id alone when the facility has no name', () => {
    expect(withFacility({ ...facility, facilityName: '' }).facilityLabel('17150-hfhs')).toBe('17150');
  });

  it('shows the facility id before the facility has loaded, or for another facility', () => {
    expect(withFacility(undefined).facilityLabel('17150-hfhs')).toBe('17150-hfhs');
    expect(withFacility(facility).facilityLabel('other-facility')).toBe('other-facility');
  });
});
