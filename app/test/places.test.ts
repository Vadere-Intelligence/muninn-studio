import { describe, expect, it } from 'vitest';
import { cityOf, formatPlace } from '../src/lib/places';

describe('formatPlace', () => {
  it('writes the region in brackets and leaves out the usual country', () => {
    expect(formatPlace('Oviedo, Asturias, ES')).toBe('Oviedo (Asturias)');
    expect(formatPlace('Barcelona, Catalonia, ES')).toBe('Barcelona (Cataluña)');
  });
  it('does not repeat a town that is also its region', () => {
    expect(formatPlace('Madrid, Madrid, Spain')).toBe('Madrid');
  });
  it('names the country when it is not the usual one', () => {
    expect(formatPlace('Lisboa, Lisboa, PT')).toBe('Lisboa (Portugal)');
    expect(formatPlace('Maracaibo, Zulia, VE')).toBe('Maracaibo (Zulia, Venezuela)');
  });
  it('copes with short or empty places', () => {
    expect(formatPlace('Gijón')).toBe('Gijón');
    expect(formatPlace(null)).toBe('');
  });
  it('takes the town alone', () => {
    expect(cityOf('Oviedo, Asturias, ES')).toBe('Oviedo');
  });
});
