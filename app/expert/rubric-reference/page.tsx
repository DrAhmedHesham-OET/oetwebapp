'use client';

import { BookOpen, Scale, Star, AlertTriangle } from 'lucide-react';
import { MotionSection, MotionItem } from '@/components/ui/motion-primitives';
import { Card } from '@/components/ui/card';
import { PageViewBeacon } from '@/components/analytics/page-view-beacon';
import { ExpertRouteHero, ExpertRouteWorkspace } from '@/components/domain/expert-route-surface';
import { CRITERION_CODES, CRITERION_LABEL, CRITERION_MAX, RAW_TOTAL_MAX } from '@/components/domain/writing/marking/shared';

const SPEAKING_RUBRIC = [
  // Linguistic criteria (0–6)
  { criterion: 'Intelligibility', scale: '0–6', bands: [
    { range: '5–6', desc: 'Easily understood throughout; clear pronunciation.' },
    { range: '3–4', desc: 'Generally understood; occasional unclear words.' },
    { range: '1–2', desc: 'Frequent misunderstandings; requires listener effort.' },
  ]},
  { criterion: 'Fluency', scale: '0–6', bands: [
    { range: '5–6', desc: 'Smooth, natural pace with appropriate pausing.' },
    { range: '3–4', desc: 'Some hesitations but maintains communication.' },
    { range: '1–2', desc: 'Frequent long pauses; broken delivery.' },
  ]},
  { criterion: 'Appropriateness of Language', scale: '0–6', bands: [
    { range: '5–6', desc: 'Language perfectly suited to clinical context and patient.' },
    { range: '3–4', desc: 'Generally appropriate with occasional misjudgements.' },
    { range: '1–2', desc: 'Frequently inappropriate register or tone.' },
  ]},
  { criterion: 'Resources of Grammar & Expression', scale: '0–6', bands: [
    { range: '5–6', desc: 'Wide range; rare errors; effective medical terminology.' },
    { range: '3–4', desc: 'Adequate range; some errors but meaning clear.' },
    { range: '1–2', desc: 'Very limited; frequent errors obscure meaning.' },
  ]},
  // Clinical Communication criteria (0–3 each, level descriptors)
  { criterion: 'Relationship Building', scale: '0–3', bands: [
    { range: '3', desc: 'Adept: clear greeting/introduction, respectful attitude, non-judgemental, genuine empathy.' },
    { range: '2', desc: 'Competent: introductions present, empathy shown but may be generic.' },
    { range: '1', desc: 'Partially effective: mechanical greeting; empathy missing or misplaced.' },
    { range: '0', desc: 'Ineffective: no greeting/introduction or disrespectful tone.' },
  ]},
  { criterion: "Understanding & Incorporating Patient's Perspective", scale: '0–3', bands: [
    { range: '3', desc: 'Adept: elicits ideas/concerns/expectations; relates explanations back to them.' },
    { range: '2', desc: 'Competent: acknowledges concerns; picks up some cues.' },
    { range: '1', desc: 'Partially effective: misses cues; concerns not explored.' },
    { range: '0', desc: 'Ineffective: ignores patient perspective.' },
  ]},
  { criterion: 'Providing Structure', scale: '0–3', bands: [
    { range: '3', desc: 'Adept: logical sequencing, explicit signposting, organised explanations.' },
    { range: '2', desc: 'Competent: generally organised; some signposting.' },
    { range: '1', desc: 'Partially effective: jumps between topics without signposting.' },
    { range: '0', desc: 'Ineffective: disorganised, confusing flow.' },
  ]},
  { criterion: 'Information Gathering', scale: '0–3', bands: [
    { range: '3', desc: 'Adept: open-then-closed questions; facilitates narrative; clarifies; summarises.' },
    { range: '2', desc: 'Competent: mostly appropriate questioning; one compound/leading question.' },
    { range: '1', desc: 'Partially effective: over-reliance on closed questions or interruptions.' },
    { range: '0', desc: 'Ineffective: leading/compound questions throughout.' },
  ]},
  { criterion: 'Information Giving', scale: '0–3', bands: [
    { range: '3', desc: 'Adept: establishes prior knowledge, pauses, checks understanding, explores further needs.' },
    { range: '2', desc: 'Competent: explains clearly; some feedback sought.' },
    { range: '1', desc: 'Partially effective: monologue-style explanation; no checking.' },
    { range: '0', desc: 'Ineffective: no prior-knowledge check, no pausing, no checking.' },
  ]},
];

const CALIBRATION_TIPS = [
  'Compare AI scores with tutor scores to identify your calibration gaps.',
  'Scores within 1 band of the tutor are considered well-calibrated.',
  'When AI and tutor scores differ by 2+, read the tutor commentary carefully.',
  'Use the "I disagree" flag to surface scoring disputes for review.',
];

export default function RubricReferencePage() {
  return (
    <ExpertRouteWorkspace>
      <PageViewBeacon event="expert_rubric_reference_viewed" />
      <ExpertRouteHero
        title="Rubric Guide"
        description="Writing criteria as scored in the marking workspace, and Speaking band descriptors."
        icon={BookOpen}
      />

      <MotionSection className="space-y-4">
        <h2 className="text-xl font-semibold text-navy flex items-center gap-2"><Scale className="w-5 h-5" aria-hidden="true" /> Writing criteria</h2>
        <Card className="p-5">
          <ul className="divide-y divide-border">
            {CRITERION_CODES.map((code) => (
              <li key={code} className="flex items-center justify-between gap-3 py-2.5 text-sm first:pt-0 last:pb-0">
                <span className="font-semibold text-navy">{CRITERION_LABEL[code]}</span>
                <span className="font-mono font-medium text-primary tabular-nums">0–{CRITERION_MAX[code]}</span>
              </li>
            ))}
          </ul>
          <p className="mt-4 text-sm text-muted">Raw total out of {RAW_TOTAL_MAX}.</p>
        </Card>
      </MotionSection>

      <MotionSection className="space-y-6">
        <h2 className="text-xl font-semibold text-navy flex items-center gap-2"><Star className="w-5 h-5" aria-hidden="true" /> Speaking Sub-test Rubric</h2>
        {SPEAKING_RUBRIC.map(r => (
          <MotionItem key={r.criterion}>
            <Card className="p-5">
              <div className="flex items-center justify-between gap-3 mb-3">
                <h3 className="font-semibold">{r.criterion}</h3>
                <span className="font-mono text-xs font-medium text-muted tabular-nums">{r.scale}</span>
              </div>
              <div className="grid gap-2">
                {r.bands.map(b => (
                  <div key={b.range} className="flex gap-3 items-start text-sm">
                    <span className="font-mono font-medium text-primary min-w-[3rem]">{b.range}</span>
                    <span className="text-muted">{b.desc}</span>
                  </div>
                ))}
              </div>
            </Card>
          </MotionItem>
        ))}
      </MotionSection>

      <MotionSection>
        <h2 className="text-xl font-semibold text-navy flex items-center gap-2 mb-4"><AlertTriangle className="w-5 h-5" aria-hidden="true" /> Calibration Tips</h2>
        <Card className="p-5">
          <ul className="space-y-2">
            {CALIBRATION_TIPS.map((tip, i) => (
              <li key={i} className="flex gap-2 text-sm"><span className="text-primary font-bold">{i + 1}.</span>{tip}</li>
            ))}
          </ul>
        </Card>
      </MotionSection>
    </ExpertRouteWorkspace>
  );
}
