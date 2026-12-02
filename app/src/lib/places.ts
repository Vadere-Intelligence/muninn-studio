/**
 * Places as the geocoder writes them ("Oviedo, Asturias, ES", "Madrid, Madrid, Spain", "Barcelona, Catalonia, ES") in the way a person in Spain
 * says them: «Oviedo (Asturias)», «Barcelona (Cataluña)», «Lisboa (Portugal)». The country only shows when it is not the usual one.
 */

const REGIONS: Record<string, string> = {
  catalonia: 'Cataluña',
  catalunya: 'Cataluña',
  andalusia: 'Andalucía',
  'basque country': 'País Vasco',
  'balearic islands': 'Islas Baleares',
  'canary islands': 'Canarias',
  'community of madrid': 'Comunidad de Madrid',
  'valencian community': 'Comunidad Valenciana',
  'comunitat valenciana': 'Comunidad Valenciana',
  'castile and leon': 'Castilla y León',
  'castilla and leon': 'Castilla y León',
  'castile-la mancha': 'Castilla-La Mancha',
  'castilla-la mancha': 'Castilla-La Mancha',
  navarre: 'Navarra',
  aragon: 'Aragón',
  'principality of asturias': 'Asturias',
  'region of murcia': 'Murcia',
  'regiao de lisboa': 'Lisboa',
};

const COUNTRIES: Record<string, string> = {
  PT: 'Portugal',
  FR: 'Francia',
  IT: 'Italia',
  DE: 'Alemania',
  GB: 'Reino Unido',
  UK: 'Reino Unido',
  US: 'Estados Unidos',
  MX: 'México',
  VE: 'Venezuela',
  AR: 'Argentina',
  CO: 'Colombia',
  CL: 'Chile',
  PE: 'Perú',
  BR: 'Brasil',
  NL: 'Países Bajos',
  BE: 'Bélgica',
  CH: 'Suiza',
  AT: 'Austria',
  IE: 'Irlanda',
  GR: 'Grecia',
  MA: 'Marruecos',
  JP: 'Japón',
  CN: 'China',
  Portugal: 'Portugal',
  France: 'Francia',
  Italy: 'Italia',
  Germany: 'Alemania',
  'United Kingdom': 'Reino Unido',
  'United States': 'Estados Unidos',
  Mexico: 'México',
  Venezuela: 'Venezuela',
  Brazil: 'Brasil',
  Netherlands: 'Países Bajos',
  Belgium: 'Bélgica',
  Switzerland: 'Suiza',
  Ireland: 'Irlanda',
  Greece: 'Grecia',
  Morocco: 'Marruecos',
  Japan: 'Japón',
};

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
  const country = parts.length >= 2 && (HOME.has(last) || COUNTRIES[last] !== undefined || /^[A-Z]{2}$/.test(last)) ? last : null;
  const middle = parts.slice(1, country ? parts.length - 1 : parts.length);
  const region = middle[0] ? (REGIONS[middle[0].toLowerCase()] ?? middle[0]) : null;
  const abroad = country && !HOME.has(country) ? (COUNTRIES[country] ?? country) : null;
  const details = [region && region.toLowerCase() !== city.toLowerCase() ? region : null, abroad].filter(Boolean);
  return details.length > 0 ? `${city} (${details.join(', ')})` : city;
}

/** Just the town: «Oviedo». */
export function cityOf(place: string | null | undefined): string {
  return (place ?? '').split(/\s*[,·]\s*/)[0]?.trim() ?? '';
}
