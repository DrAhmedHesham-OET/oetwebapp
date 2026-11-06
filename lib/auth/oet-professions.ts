/** The twelve OET professions in the Welcome's order. Mirrors CandidateProfileService.OetProfessionIds, which validates the answer. */
export const OET_PROFESSIONS = [
  { id: 'medicine', label: 'Medicine' },
  { id: 'nursing', label: 'Nursing' },
  { id: 'dentistry', label: 'Dentistry' },
  { id: 'pharmacy', label: 'Pharmacy' },
  { id: 'physiotherapy', label: 'Physiotherapy' },
  { id: 'dietetics', label: 'Dietetics' },
  { id: 'occupational-therapy', label: 'Occupational Therapy' },
  { id: 'optometry', label: 'Optometry' },
  { id: 'podiatry', label: 'Podiatry' },
  { id: 'radiography', label: 'Radiography' },
  { id: 'speech-pathology', label: 'Speech Pathology' },
  { id: 'veterinary', label: 'Veterinary Science' },
] as const;
