import type {EncounterCode} from '../../../core/api/contracts';

/**
 * A representative sample for offline mock mode — deliberately NOT the real catalog.
 */
const SAMPLE_CODES: EncounterCode[] = [
  {
    system: 'CPT',
    code: '34830',
    display:
      'Open repair of infrarenal aortic aneurysm or dissection, plus repair of associated arterial trauma, following unsuccessful endovascular repair; tube prosthesis',
    category: 'AAA',
    categoryName: 'Abdominal aortic aneurysm repair'
  },
  {
    system: 'CPT',
    code: '35082',
    display:
      'Direct repair of aneurysm, pseudoaneurysm, or excision (partial or total) and graft insertion, with or without patch graft; for ruptured aneurysm, abdominal aorta',
    category: 'AAA',
    categoryName: 'Abdominal aortic aneurysm repair'
  },
  {
    system: 'CPT',
    code: '23900',
    display: 'Interthoracoscapular amputation (forequarter)',
    category: 'AMP',
    categoryName: 'Limb amputation'
  },
  {
    system: 'CPT',
    code: '23920',
    display: 'Disarticulation of shoulder',
    category: 'AMP',
    categoryName: 'Limb amputation'
  },
  {
    system: 'CPT',
    code: '49402',
    display: 'Removal of peritoneal foreign body from peritoneal cavity',
    category: 'XLAP',
    categoryName: 'Exploratory laparotomy'
  },
  {
    system: 'SNOMED',
    code: '4525004',
    display: 'Emergency department patient visit',
    category: 'ENC',
    categoryName: 'Encounter Type / Admission Status'
  },
  {
    system: 'SNOMED',
    code: '183452005',
    display: 'Emergency hospital admission',
    category: 'ENC',
    categoryName: 'Encounter Type / Admission Status'
  },
  {
    system: 'SNOMED',
    code: '32485007',
    display: 'Hospital admission',
    category: 'ENC',
    categoryName: 'Encounter Type / Admission Status'
  },
  {
    system: 'SNOMED',
    code: '8715000',
    display: 'Hospital admission, elective',
    category: 'ENC',
    categoryName: 'Encounter Type / Admission Status'
  },
  {
    system: 'SNOMED',
    code: '448951000000000',
    display: 'Admission to observation unit',
    category: 'ENC',
    categoryName: 'Encounter Type / Admission Status'
  }
];

/** Enough generated codes per system that the typeahead (10 a page) and the reference dialog (25 a page) both load more than one page. */
const GENERATED_COUNT = 40;

const GENERATED_CODES: EncounterCode[] = Array.from({length: GENERATED_COUNT}, (_, index) => {
  const n = String(index + 1).padStart(2, '0');
  return [
    {system: 'CPT', code: `9${n}01`, display: `Sample hospital admission procedure ${n}`, category: 'GEN', categoryName: 'Generated sample'},
    {system: 'SNOMED', code: `7100${n}`, display: `Sample hospital admission finding ${n}`, category: 'GEN', categoryName: 'Generated sample'}
  ];
}).flat();

export const ENCOUNTER_REFERENCE_CODES: EncounterCode[] = [...SAMPLE_CODES, ...GENERATED_CODES];
