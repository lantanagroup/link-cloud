import {describe, expect, it} from 'vitest';
import {
  censusFrequencyMinutes,
  isFhirId,
  isInsecureUrl,
  isIntInRange,
  isPullTime,
  isPullTimeOrderValid,
  isSafeDisplayText,
  isServerPageUrl,
  isValidFhirServerUrl,
  isValidLagSeconds,
  parseIsoDurationSeconds
} from './rules';

describe('isValidFhirServerUrl', () => {
  it.each([
    'https://fhir.example.org',
    'http://fhir.example.org/r4',
    'http://localhost:8080/fhir',
    'http://10.0.0.5/fhir',
    'http://[::1]:8080/fhir',
    'http://[::1]:8080/',
    'https://[::1]',
    'https://fhir.example.org./r4',
    'http://fhir.example.org.',
    'https://user@fhir.example.org/r4',
    'https://fhir.example.org:8443/r4?x=1#f',
    'https://FHIR.Example.ORG/R4',
    'HTTPS://fhir.example.org'
  ])('accepts %s (as the BFF does)', url => {
    expect(isValidFhirServerUrl(url)).toBe(true);
  });

  it.each([
    'fhir.example.org',
    'ftp://fhir.example.org',
    'https://fhir',
    'https://fhir.example.org/a b',
    'https://fhir.example.org/<x>',
    'https://fhir.example.org/[x]',
    'https://fhir.example.org/{r4}',
    'https://fhir.example.org/\tr4',
    'https://fhir.example.org/%zz',
    'https://fhir..example.org',
    'https:fhir.example.org',
    ''
  ])('rejects %j (as the BFF does)', url => {
    expect(isValidFhirServerUrl(url)).toBe(false);
  });
});

describe('isInsecureUrl', () => {
  it('flags an http:// address, whatever its case, and nothing else', () => {
    expect(isInsecureUrl('http://fhir.example.org/R4')).toBe(true);
    expect(isInsecureUrl('HTTP://fhir.example.org')).toBe(true);
    expect(isInsecureUrl('https://fhir.example.org/R4')).toBe(false);
    expect(isInsecureUrl('ftp://fhir.example.org')).toBe(false);
  });
});

describe('isServerPageUrl', () => {
  it.each([
    'https://fhir.example.org/R4/Patient',
    'https://fhir.example.org/R4/patient/123',
    'https://fhir.example.org/R4/metadata',
    'https://fhir.example.org/R4/Encounter/',
    'https://fhir.example.org/R4/Location',
    'https://fhir.example.org/R4/Observation',
    'https://fhir.example.org/R4?_format=json',
    'https://fhir.example.org/R4#top'
  ])('flags %j as a page inside the server', url => {
    expect(isServerPageUrl(url)).toBe(true);
  });

  it.each(['https://fhir.example.org/R4', 'https://fhir.example.org/api/FHIR/R4/', 'https://fhir.example.org/PatientAccess/R4'])(
    'accepts the server root %j',
    url => {
      expect(isServerPageUrl(url)).toBe(false);
    }
  );
});

describe('durations', () => {
  it('parses ISO durations the way XmlConvert does', () => {
    expect(parseIsoDurationSeconds('P1DT2H30M')).toBe(86_400 + 2 * 3600 + 30 * 60);
    expect(parseIsoDurationSeconds('PT24H')).toBe(86_400);
    expect(parseIsoDurationSeconds(' PT0S ')).toBe(0);
    expect(parseIsoDurationSeconds('-PT1H')).toBe(-3600);
  });

  it.each(['P', 'PT', 'P1DT', '1D', 'P1H', 'PT1.5', 'abc'])('rejects %s', value => {
    expect(parseIsoDurationSeconds(value)).toBeNull();
  });

  it('allows a lag of whole minutes up to 59 days', () => {
    expect(isValidLagSeconds(0)).toBe(true);
    expect(isValidLagSeconds(59 * 86_400 + 23 * 3600 + 59 * 60)).toBe(true);
    expect(isValidLagSeconds(60 * 86_400)).toBe(false);
    expect(isValidLagSeconds(90)).toBe(false);
    expect(isValidLagSeconds(-60)).toBe(false);
  });

  it('reads a census frequency as minutes', () => {
    expect(censusFrequencyMinutes('PT1H30M')).toBe(90);
    expect(censusFrequencyMinutes('PT0H60M')).toBe(60);
    expect(censusFrequencyMinutes('P1D')).toBeNull();
  });
});

// The same lists as FieldValidationRulesDisplayTextTests on the BFF.
describe('isSafeDisplayText', () => {
  it.each([
    "St Mary's Hospital",
    'Mercy & Grace Medical Center',
    'Hôpital Saint-Jean (Nord)',
    'Clinic #4 / East Wing, "Main"',
    'Hospital 100%'
  ])('accepts %s', value => {
    expect(isSafeDisplayText(value)).toBe(true);
  });

  it.each([
    '<script>alert(1)</script>',
    "St Mary's <b>North</b>",
    'Greater > Lesser',
    'Line\nBreak',
    'Tab\tName',
    'Null\0Char',
    'Zero​Width',
    'Bidi‮Override'
  ])('rejects %j', value => {
    expect(isSafeDisplayText(value)).toBe(false);
  });
});

describe('simple rules', () => {
  it('checks FHIR ids, times and ranges', () => {
    expect(isFhirId('list-1.a')).toBe(true);
    expect(isFhirId('list 1')).toBe(false);
    expect(isFhirId('x'.repeat(65))).toBe(false);
    expect(isPullTime('23:59')).toBe(true);
    expect(isPullTime('24:00')).toBe(false);
    expect(isPullTime('9:00')).toBe(false);
    expect(isPullTimeOrderValid('08:00', '17:00')).toBe(true);
    expect(isPullTimeOrderValid('17:00', '17:00')).toBe(false);
    expect(isIntInRange(8, {min: 1, max: 8})).toBe(true);
    expect(isIntInRange(1.5, {min: 1, max: 8})).toBe(false);
  });
});
