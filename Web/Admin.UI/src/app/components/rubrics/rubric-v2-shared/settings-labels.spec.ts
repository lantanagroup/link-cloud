import { IRubricSettings } from '../../../interfaces/validation/rubric.interface';
import { checkTypeName, checkTypeOption, dimensionDescription, dimensionName } from './settings-labels';

describe('settings labels', () => {
  const settings = {
    checkTypes: [{ type: 'VALUESET', parameters: [], supported: true, label: 'Value set', description: 'Checks that a code is in a value set.' }],
    dimensionDetails: [{ code: 'CURRENCY', label: 'Recency', description: 'Data is recent enough.' }]
  } as unknown as IRubricSettings;

  it('names check types and dimensions as the service does', () => {
    expect(checkTypeName('VALUESET', settings)).toBe('Value set');
    expect(dimensionName('CURRENCY', settings)).toBe('Recency');
    expect(dimensionDescription('CURRENCY', settings)).toBe('Data is recent enough.');
    expect(checkTypeOption('VALUESET', settings)).toEqual({ value: 'VALUESET', label: 'Value set', description: 'Checks that a code is in a value set.' });
  });

  it('falls back to the local labels when the settings could not be read or do not list the code', () => {
    expect(dimensionName('CONFORMANCE', null)).toBe('Conformance');
    expect(dimensionName('CONFORMANCE', settings)).toBe('Conformance');
    expect(checkTypeName('FHIRPATH', null)).toBeTruthy();
    expect(dimensionDescription('CONFORMANCE', settings)).toBeUndefined();
  });
});
