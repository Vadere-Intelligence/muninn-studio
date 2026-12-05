/**
 * Places as the geocoder writes them ("Oviedo, Asturias, ES", "Madrid, Madrid, Spain", "Barcelona, Catalonia, ES") in the way a person in Spain
 * says them: «Oviedo (Asturias)», «Barcelona (Cataluña)», «Lisboa (Portugal)». The country only shows when it is not the usual one.
 */
import { INTL_TAG } from '@shared/i18n';
import { getLocale, tDynamic } from './i18n';

/** What the geocoder may write for a region, in lower case, and the id of its name in the catalogue (`library.places.region.<id>`). */
const REGIONS: Record<string, string> = {
  catalonia: 'catalonia',
  catalunya: 'catalonia',
  andalusia: 'andalusia',
  'basque country': 'basqueCountry',
  'balearic islands': 'balearicIslands',
  'canary islands': 'canaryIslands',
  'community of madrid': 'madrid',
  'valencian community': 'valencia',
  'comunitat valenciana': 'valencia',
  'castile and leon': 'castileLeon',
  'castilla and leon': 'castileLeon',
  'castile-la mancha': 'castileLaMancha',
  'castilla-la mancha': 'castileLaMancha',
  navarre: 'navarre',
  aragon: 'aragon',
  'principality of asturias': 'asturias',
  'region of murcia': 'murcia',
  'regiao de lisboa': 'lisbon',
};

/** Country names the geocoder writes in full, and their ISO code (the name shown comes from `Intl.DisplayNames` in the active language). */
const COUNTRY_CODES: Record<string, string> = {
  Portugal: 'PT',
  France: 'FR',
  Italy: 'IT',
  Germany: 'DE',
  'United Kingdom': 'GB',
  'United States': 'US',
  Mexico: 'MX',
  Venezuela: 'VE',
  Brazil: 'BR',
  Netherlands: 'NL',
  Belgium: 'BE',
  Switzerland: 'CH',
  Ireland: 'IE',
  Greece: 'GR',
  Morocco: 'MA',
  Japan: 'JP',
  UK: 'GB',
};

function countryName(country: string): string {
  const code = COUNTRY_CODES[country] ?? (/^[A-Z]{2}$/.test(country) ? country : null);
  if (!code) {
    return country;
  }
  try {
    return new Intl.DisplayNames([INTL_TAG[getLocale()]], { type: 'region' }).of(code) ?? country;
  } catch {
    return country;
  }
}

const HOME = new Set(['ES', 'Spain', 'España']);

/** «Oviedo, Asturias, ES» → «Oviedo (Asturias)». Anything it does not understand is returned as it came. */
export function formatPlace(place: string | null | undefined): string {
  if (!place) {
    return '';
  }
  const parts = place
    .split(/\s*[,·]\s*/)
    .map((p) => p.trim())
    .filter(Boolean);
  if (parts.length === 0) {
    return '';
  }
  const city = parts[0]!;
  if (parts.length === 1) {
    return city;
  }
  const last = parts[parts.length - 1]!;
  const country = parts.length >= 2 && (HOME.has(last) || COUNTRY_CODES[last] !== undefined || /^[A-Z]{2}$/.test(last)) ? last : null;
  const middle = parts.slice(1, country ? parts.length - 1 : parts.length);
  const regionId = middle[0] ? REGIONS[middle[0].toLowerCase()] : undefined;
  const region = middle[0] ? (regionId ? tDynamic(`library.places.region.${regionId}`, middle[0]) : middle[0]) : null;
  const abroad = country && !HOME.has(country) ? countryName(country) : null;
  const details = [region && region.toLowerCase() !== city.toLowerCase() ? region : null, abroad].filter(Boolean);
  return details.length > 0 ? `${city} (${details.join(', ')})` : city;
}

/** Just the town: «Oviedo». */
export function cityOf(place: string | null | undefined): string {
  return (place ?? '').split(/\s*[,·]\s*/)[0]?.trim() ?? '';
}
