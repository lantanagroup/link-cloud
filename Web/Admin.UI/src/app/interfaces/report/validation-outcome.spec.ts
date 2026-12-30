import { validationMessageCountLabel, validationOutcomeDisplay } from './validation-outcome';

// LEGLINK-1236: the validation result is shown beside the Reporting Status, not as one more status.
describe('validation outcome display', () => {
  it('says a patient passed validation', () => {
    expect(validationOutcomeDisplay(true)).toEqual({ label: 'Passed', class: 'validation-outcome validation-outcome-passed' });
  });

  // Such a patient is still submitted, so this must not borrow the Failed wording or its colour.
  it('says a patient did not pass, without calling it a failure', () => {
    const display = validationOutcomeDisplay(false)!;

    expect(display.label).toBe('Not passed');
    expect(display.class).toBe('validation-outcome validation-outcome-notPassed');
    expect(display.class).not.toContain('failure');
  });

  [null, undefined].forEach(notValidated => {
    it(`shows nothing for a patient that has not been validated (${JSON.stringify(notValidated)})`, () => {
      expect(validationOutcomeDisplay(notValidated)).toBeUndefined();
    });
  });

  it('counts the validation messages in words', () => {
    expect(validationMessageCountLabel(0)).toBe('No messages');
    expect(validationMessageCountLabel(1)).toBe('1 message');
    expect(validationMessageCountLabel(12)).toBe('12 messages');
  });

  [null, undefined].forEach(missing => {
    it(`says nothing about messages when the count was not recorded (${JSON.stringify(missing)})`, () => {
      expect(validationMessageCountLabel(missing)).toBe('');
    });
  });
});
