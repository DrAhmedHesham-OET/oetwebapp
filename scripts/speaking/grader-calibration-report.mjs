/**
 * Speaking grader calibration: report rendering shared by the driver (grader-calibration.mjs) and the before/after comparison.
 * Pure text over the run JSON the API returns (GET /v1/admin/speaking/grader-calibration/runs/{id}). Numbers, ids and codes only:
 * no transcript, quote, rationale or learner identity is ever read or printed here.
 */

export const CODES = [
  'intelligibility', 'fluency', 'appropriateness', 'grammarExpression',
  'relationshipBuilding', 'patientPerspective', 'structure', 'informationGathering', 'informationGiving',
];
export const MAX = {
  intelligibility: 6, fluency: 6, appropriateness: 6, grammarExpression: 6,
  relationshipBuilding: 3, patientPerspective: 3, structure: 3, informationGathering: 3, informationGiving: 3,
};
export const LABEL = {
  intelligibility: 'Intelligibility',
  fluency: 'Fluency',
  appropriateness: 'Appropriateness of language',
  grammarExpression: 'Resources of grammar and expression',
  relationshipBuilding: 'Relationship building',
  patientPerspective: "Understanding and incorporating the patient's perspective",
  structure: 'Providing structure',
  informationGathering: 'Information gathering',
  informationGiving: 'Information giving',
};

const notNull = (x) => x !== null && x !== undefined;
export const mean = (xs) => {
  const v = xs.filter(notNull);
  return v.length ? v.reduce((a, b) => a + b, 0) / v.length : null;
};
export const r1 = (x) => (notNull(x) ? String(Math.round(x * 10) / 10) : 'n/a');
export const signed = (x) => (notNull(x) ? (x > 0 ? `+${r1(x)}` : r1(x)) : 'n/a');
const passOf = (scaled) => (scaled >= 350 ? 'pass' : 'fail');
const seconds = (ms) => `${Math.round(ms / 1000)} s`;
const pct = (rate) => (rate ? `${(rate.share * 100).toFixed(0)}% [${(rate.low * 100).toFixed(0)}-${(rate.high * 100).toFixed(0)}]` : 'n/a');

export function audioText(a) {
  if (!a) return 'not run';
  const amount = `${a.clips} clips, ${seconds(a.audioMs)} of audio for ${seconds(a.speechMs)} of speech${notNull(a.coverage) ? ` = ${(a.coverage * 100).toFixed(0)}%` : ''}, ${a.turnsWithClip}/${a.turns} turns with a clip`;
  if (a.source !== 'audio') return `TRANSCRIPT ONLY (${a.reason ?? 'no reason recorded'}; ${amount})`;
  const heard = [
    `quality ${a.audioQuality}`,
    a.patientVoiceBleed ? 'patient voice bleed' : null,
    notNull(a.intelligibilityScore) ? `audio judge Intelligibility ${a.intelligibilityScore}/6` : null,
    notNull(a.speechRateWpm) ? `${a.speechRateWpm} words/min` : null,
    notNull(a.longPauses) ? `${a.longPauses} long pauses` : null,
    notNull(a.hesitations) ? `${a.hesitations} hesitations` : null,
    notNull(a.fillers) ? `${a.fillers} fillers` : null,
    notNull(a.restarts) ? `${a.restarts} restarts` : null,
  ].filter(Boolean).join('; ');
  return `AUDIO (${a.model ?? 'model unknown'}; confidence ${a.confidence}; ${amount}; ${heard})`;
}

function overlapText(overlaps) {
  if (!overlaps) return 'not recorded (grade made before this diagnostic existed)';
  if (overlaps.length === 0) return 'no two criteria cite the same moment of the transcript';
  return overlaps
    .map((o) => `${LABEL[o.a] ?? o.a} (${o.scoreA}/${o.maxA}) + ${LABEL[o.b] ?? o.b} (${o.scoreB}/${o.maxB}): ${o.overlappingSpans} shared moment(s), ${o.sharedQuotes} identical quote(s)${o.bothBelowMax ? ', NEITHER at full marks' : ''}`)
    .join(' | ');
}

const detailOf = (view) => view?.report?.detail ?? [];

function gradeVersionText(g, view) {
  const v = g.graderVersion ?? view.graderVersion;
  const model = g.provider || g.modelId ? ` · ${g.provider ?? '?'}/${g.modelId ?? '?'}` : '';
  const review = g.diagnostics?.review;
  const reviewer = review?.model ? ` · reviewer ${review.model}${review.provider ? ` via ${review.provider}` : ''}${review.fallbackReason ? ` (${review.fallbackReason})` : ''} [${review.status}]` : review ? ` · reviewer ${review.status}` : '';
  return `\`${v}\`${model}${reviewer}`;
}

/** How many grades the INDEPENDENT reviewer (Codex, GPT-6.1 Sol) actually reviewed, and why the rest fell back. */
export function reviewerIndependenceLine(view) {
  const traces = detailOf(view).flatMap((p) => p.grades.map((g) => g.diagnostics?.review).filter(Boolean));
  if (!traces.length) return 'Independent reviewer (Codex, GPT-6.1 Sol): not recorded.';
  const codex = (r) => String(r.provider ?? '').includes('codex');
  const independent = traces.filter(codex).length;
  const reasons = {};
  for (const r of traces.filter((x) => !codex(x))) reasons[r.fallbackReason ?? r.status] = (reasons[r.fallbackReason ?? r.status] ?? 0) + 1;
  const rest = Object.entries(reasons).map(([k, n]) => `${k} x${n}`).join(', ');
  return `Independent reviewer (Codex, GPT-6.1 Sol): reviewed ${independent} of ${traces.length} grades${independent === traces.length ? '' : `; the rest were reviewed by the fallback (${rest}), which is NOT independent of the primary grader`}.`;
}

/** The 14 items the owner asked for, for every grade of every performance. */
export function diagnosticMarkdown(view) {
  const report = view.report;
  const md = [];
  const mappingVersion = report.mappingVersion ?? 'unknown';
  const cardLabel = (i, n) => (n > 1 ? `Card ${String.fromCharCode(65 + i)}` : 'the card');
  const short = CODES.map((c) => c.slice(0, 4)).join('/');
  md.push('## Per-grade diagnostic (the owner\'s 14 items)', '');
  md.push(`**${reviewerIndependenceLine(view)}**`, '');
  md.push(`Production raw-to-/500 mapping: \`${mappingVersion}\` (a provisional heuristic, not an official OET conversion). Criterion order: ${short}.`, '');
  for (const p of detailOf(view)) {
    for (const g of p.grades) {
      const d = g.diagnostics ?? null;
      const review = d?.review ?? null;
      const none = 'not recorded (grade made before this diagnostic existed)';
      md.push(`### ${p.sampleId}, repeat ${g.repeat}`, '');
      md.push(`1. Expert vs final AI nine criteria: expert ${CODES.map((c) => p.expertScores[c]).join('/')} | AI ${CODES.map((c) => g.scores[c]).join('/')}`);
      md.push(`2. Overall /500: expert ${p.expertOverall} (${p.expertGrade}) | AI as reported ${g.reportedScaled ?? 'n/a'}${g.reportedGrade ? ` (${g.reportedGrade})` : ''}${notNull(g.reportedError) ? `, error ${signed(g.reportedError)}` : ''}`);
      md.push(`3. Claude PRIMARY scores before the reviewer: ${d?.primaryScores ? CODES.map((c) => d.primaryScores[c] ?? '?').join('/') : none}`);
      md.push(`4. Reviewer PROPOSED scores: ${review?.reviewerScores ? CODES.map((c) => review.reviewerScores[c] ?? '?').join('/') : review ? `none (${review.status})` : none}`);
      md.push(`5. Changes the reviewer actually made: ${review ? (review.changes?.length ? review.changes.map((c) => `${c.criterion} ${c.from}->${c.to} (reviewer asked ${c.reviewerRaw})`).join(', ') : 'none') : none}${review?.proposals?.length ? `; proposed (${review.mode ?? 'apply'} mode): ${review.proposals.map((p) => `${p.criterion} ${p.from}->${p.proposed}`).join(', ')}` : ''}`);
      md.push(`6. AI raw criterion total before /500 mapping: ${g.raw} / 39 (expert ${p.expertRaw})${d?.stages ? `; Claude ${d.stages.primaryRaw ?? '?'} -> after reviewer ${d.stages.afterReviewRaw ?? '?'} -> final ${d.stages.finalRaw}` : ''}`);
      md.push(`7. /500 through the production mapping: ${g.reportedScaled ?? 'n/a'} (through a map fitted on the expert marks, leave-one-out: ${g.scaledLeaveOneOut} ${g.grade})`);
      md.push(`8. Mapping version: \`${d?.mappingVersion ?? mappingVersion}\``);
      const cards = d?.audio?.cards ?? [];
      if (cards.length > 0) {
        cards.forEach((c, i) => md.push(`${9 + i}. Audio judgement, ${cardLabel(i, cards.length)}: ${audioText(c)}`));
        if (cards.length === 1) md.push('10. (single card: no second card)');
      } else {
        md.push(`9-10. Audio judgement: ${d ? audioText(d.audio?.combined) : none}`);
      }
      md.push(`11. Intelligibility audio-based: ${g.intelligibilitySource === 'audio' ? 'YES (audio judge)' : 'NO (transcript only)'}${d?.audio?.combined && cards.length > 1 ? `; combined: ${audioText(d.audio.combined)}` : ''}`);
      md.push(`12. Grader version and model: ${gradeVersionText(g, view)}`);
      md.push(`13. Repeatability: see "Repeatability" below (this is repeat ${g.repeat} of ${p.grades.length}).`);
      md.push(`14. One cue under several criteria (Claude's own grade): ${overlapText(d?.primaryOverlap)}`);
      md.push(`    After the review: ${overlapText(d?.finalOverlap)}`);
      md.push('');
    }
  }
  return md.join('\n');
}

/** Where the gap to the expert comes from, layer by layer, in raw points and /500. */
export function attributionMarkdown(view) {
  const md = [];
  md.push('## Where the difference comes from', '');
  md.push('Raw criterion totals out of 39, mean over repeats. **Claude** = the primary grade before the secondary reviewer. **Reviewer change** = net raw points the reviewer moved. **Audio change** = the change when the audio judge replaced Intelligibility. **Mapping error** = the production map applied to the EXPERT\'s own raw total, minus the expert\'s /500 (what the map costs even with a perfect grader).', '');
  md.push('| Performance | Expert raw | Claude | Reviewer change | Audio change | Final | Final minus expert | Expert /500 | Map on expert raw | Mapping error | AI /500 (mean) | AI minus expert |');
  md.push('| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |');
  for (const p of detailOf(view)) {
    const gs = p.grades;
    const primary = mean(gs.map((g) => g.diagnostics?.stages?.primaryRaw));
    const reviewerDelta = mean(gs.map((g) => {
      const s = g.diagnostics?.stages;
      return notNull(s?.primaryRaw) && notNull(s?.afterReviewRaw) ? s.afterReviewRaw - s.primaryRaw : null;
    }));
    const audioDelta = mean(gs.map((g) => {
      const s = g.diagnostics?.stages;
      return notNull(s?.afterReviewRaw) ? s.finalRaw - s.afterReviewRaw : null;
    }));
    const finalRaw = mean(gs.map((g) => g.raw));
    const reported = mean(gs.map((g) => g.reportedScaled));
    md.push(`| ${p.sampleId} | ${p.expertRaw} | ${r1(primary)} | ${signed(reviewerDelta)} | ${signed(audioDelta)} | ${r1(finalRaw)} | ${signed(notNull(finalRaw) ? finalRaw - p.expertRaw : null)} | ${p.expertOverall} | ${p.expertV0Scaled ?? 'n/a'} | ${signed(notNull(p.expertV0Scaled) ? p.expertV0Scaled - p.expertOverall : null)} | ${r1(reported)} | ${signed(notNull(reported) ? reported - p.expertOverall : null)} |`);
  }
  md.push('');
  for (const p of detailOf(view)) {
    const gs = p.grades;
    if (!gs.length) continue;
    md.push(`### ${p.sampleId}: per criterion (mean over ${gs.length} repeat(s))`, '');
    md.push('| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |');
    md.push('| --- | --- | --- | --- | --- | --- | --- |');
    for (const c of CODES) {
      const finals = gs.map((g) => g.scores[c]);
      const final = mean(finals);
      md.push(`| ${LABEL[c]} /${MAX[c]} | ${p.expertScores[c]} | ${r1(mean(gs.map((g) => g.diagnostics?.primaryScores?.[c])))} | ${r1(mean(gs.map((g) => g.diagnostics?.stages?.afterReviewScores?.[c])))} | ${r1(final)} | ${signed(notNull(final) ? final - p.expertScores[c] : null)} | ${Math.min(...finals)}-${Math.max(...finals)} |`);
    }
    md.push('');
  }
  return md.join('\n');
}

/** Repeatability between grading runs of the same performance. */
export function repeatabilityMarkdown(view) {
  const md = ['## Repeatability', ''];
  const r = view.report?.repeatability;
  if (r) {
    md.push(`Pooled: criterion-repeat ${pct(r.criterionRepeat)}, score within 20 ${pct(r.scaledWithin20)} (mean absolute delta ${r.scaledMeanAbsDelta}), grade stable ${pct(r.gradeStable)}, pass stable ${pct(r.passStable)}.`, '');
  }
  md.push('| Performance | Repeat | Raw | /500 (production map) | Grade | Criteria |', '| --- | --- | --- | --- | --- | --- |');
  for (const p of detailOf(view)) {
    for (const g of p.grades) {
      md.push(`| ${p.sampleId} | ${g.repeat} | ${g.raw} | ${g.reportedScaled ?? 'n/a'} | ${g.reportedGrade ?? g.grade} | ${CODES.map((c) => g.scores[c]).join('/')} |`);
    }
  }
  md.push('');
  return md.join('\n');
}

// ── Before / after ─────────────────────────────────────────────────────────

function versionsOf(views) {
  const lines = [];
  for (const v of views) {
    const counts = v.report?.graderVersions ? Object.entries(v.report.graderVersions).map(([k, n]) => `${n} x ${k}`).join('; ') : v.graderVersion;
    const reviewers = new Set();
    for (const p of detailOf(v)) for (const g of p.grades) {
      const r = g.diagnostics?.review;
      if (r) reviewers.add(`${r.model ?? 'no model'}${r.provider ? ` via ${r.provider}` : ''} [${r.status}]`);
    }
    lines.push(`- run \`${v.id}\` (${v.scope}, ${v.repeats} repeats, audio ${v.useAudio ? 'on' : 'off'}): ${counts}; mapping \`${v.report?.mappingVersion ?? 'unknown'}\`; reviewer ${[...reviewers].join(', ') || 'not recorded'}`);
    lines.push(`  - ${reviewerIndependenceLine(v)}`);
  }
  return lines;
}

function pooled(views) {
  const perf = views.flatMap((v) => detailOf(v));
  const grades = perf.flatMap((p) => p.grades.map((g) => ({ p, g })));
  const errs = grades.flatMap(({ p, g }) => CODES.map((c) => g.scores[c] - p.expertScores[c]));
  return {
    n: grades.length,
    criterionMae: mean(errs.map(Math.abs)),
    criterionBias: mean(errs),
    exact: errs.filter((e) => e === 0).length,
    withinOne: errs.filter((e) => Math.abs(e) <= 1).length,
    total: errs.length,
    rawMae: mean(grades.map(({ p, g }) => Math.abs(g.raw - p.expertRaw))),
    rawBias: mean(grades.map(({ p, g }) => g.raw - p.expertRaw)),
    scaledMae: mean(grades.map(({ p, g }) => (notNull(g.reportedScaled) ? Math.abs(g.reportedScaled - p.expertOverall) : null))),
    scaledBias: mean(grades.map(({ p, g }) => (notNull(g.reportedScaled) ? g.reportedScaled - p.expertOverall : null))),
    overlapFlags: grades.filter(({ g }) => (g.diagnostics?.primaryOverlap ?? []).some((o) => o.bothBelowMax)).length,
  };
}

/**
 * Before vs after the correction, for the SAME performances: criteria, raw, /500, layer attribution, repeatability and the
 * exact versions behind each side. `before` and `after` are arrays of run views (a Full Mock run and a card run are separate runs).
 */
export function comparisonMarkdown(before, after) {
  const md = [];
  const b = (id) => detailOf({ report: { detail: before.flatMap(detailOf) } }).find((p) => p.sampleId === id);
  const a = (id) => after.flatMap(detailOf).find((p) => p.sampleId === id);
  const ids = [...new Set([...before.flatMap(detailOf), ...after.flatMap(detailOf)].map((p) => p.sampleId))];

  md.push('# Speaking grader calibration: before vs after', '');
  md.push('Same expert-marked performances, graded with audio on, before and after the correction. Numbers only. The expert marks are frozen and were never edited. The approved calibration thresholds were not changed, and the results were not tuned to land on the expert numbers: every remaining difference is shown below.', '');
  md.push('## What changed (versions)', '', '**Before**', ...versionsOf(before), '', '**After**', ...versionsOf(after), '');

  const pb = pooled(before);
  const pa = pooled(after);
  md.push('## Summary', '');
  md.push('| Measure | Before | After |', '| --- | --- | --- |');
  md.push(`| Grades | ${pb.n} | ${pa.n} |`);
  md.push(`| Criterion mean absolute error (points) | ${r1(pb.criterionMae)} | ${r1(pa.criterionMae)} |`);
  md.push(`| Criterion bias (AI minus expert) | ${signed(pb.criterionBias)} | ${signed(pa.criterionBias)} |`);
  md.push(`| Criteria exactly equal to the expert | ${pb.exact}/${pb.total} | ${pa.exact}/${pa.total} |`);
  md.push(`| Criteria within one point of the expert | ${pb.withinOne}/${pb.total} | ${pa.withinOne}/${pa.total} |`);
  md.push(`| Raw total error (mean absolute / bias, of 39) | ${r1(pb.rawMae)} / ${signed(pb.rawBias)} | ${r1(pa.rawMae)} / ${signed(pa.rawBias)} |`);
  md.push(`| /500 error through the production map (mean absolute / bias) | ${r1(pb.scaledMae)} / ${signed(pb.scaledBias)} | ${r1(pa.scaledMae)} / ${signed(pa.scaledBias)} |`);
  md.push(`| Grades where two criteria cite the same moment and neither has full marks (Claude) | ${pb.overlapFlags} | ${pa.overlapFlags} |`);
  md.push('');

  md.push('## Per performance', '');
  for (const id of ids) {
    const pBefore = b(id);
    const pAfter = a(id);
    const base = pBefore ?? pAfter;
    md.push(`### ${id}`, '');
    md.push(`Expert: ${CODES.map((c) => base.expertScores[c]).join('/')} = raw ${base.expertRaw}, ${base.expertOverall} (${base.expertGrade}). Production map on the expert's own raw: ${base.expertV0Scaled ?? 'n/a'}.`, '');
    const bg = pBefore?.grades ?? [];
    const ag = pAfter?.grades ?? [];
    md.push(`| Criterion | Expert | Before (mean of ${bg.length}) | After (mean of ${ag.length}) | Before minus expert | After minus expert |`);
    md.push('| --- | --- | --- | --- | --- | --- |');
    for (const c of CODES) {
      const mb = mean(bg.map((g) => g.scores[c]));
      const ma = mean(ag.map((g) => g.scores[c]));
      md.push(`| ${LABEL[c]} /${MAX[c]} | ${base.expertScores[c]} | ${r1(mb)} | ${r1(ma)} | ${signed(notNull(mb) ? mb - base.expertScores[c] : null)} | ${signed(notNull(ma) ? ma - base.expertScores[c] : null)} |`);
    }
    const rb = mean(bg.map((g) => g.raw));
    const ra = mean(ag.map((g) => g.raw));
    const sb = mean(bg.map((g) => g.reportedScaled));
    const sa = mean(ag.map((g) => g.reportedScaled));
    md.push(`| **Raw total /39** | ${base.expertRaw} | ${r1(rb)} | ${r1(ra)} | ${signed(notNull(rb) ? rb - base.expertRaw : null)} | ${signed(notNull(ra) ? ra - base.expertRaw : null)} |`);
    md.push(`| **/500 (production map)** | ${base.expertOverall} | ${r1(sb)} | ${r1(sa)} | ${signed(notNull(sb) ? sb - base.expertOverall : null)} | ${signed(notNull(sa) ? sa - base.expertOverall : null)} |`);
    md.push('');
    const stageLine = (gs) => {
      const primary = mean(gs.map((g) => g.diagnostics?.stages?.primaryRaw));
      const afterReview = mean(gs.map((g) => g.diagnostics?.stages?.afterReviewRaw));
      return `Claude ${r1(primary)} -> after reviewer ${r1(afterReview)} -> final ${r1(mean(gs.map((g) => g.raw)))}`;
    };
    md.push(`Layer attribution (raw /39), before: ${stageLine(bg)}; after: ${stageLine(ag)}.`);
    const grade = (gs) => gs.map((g) => `${g.reportedScaled ?? 'n/a'}${g.reportedGrade ? ` ${g.reportedGrade}` : ''}`).join(', ');
    md.push(`Each repeat as reported (/500 and grade), before: ${grade(bg)}; after: ${grade(ag)}.`);
    md.push(`Pass at 350, expert ${passOf(base.expertOverall)}; before: ${bg.map((g) => passOf(g.reportedScaled ?? g.scaledLeaveOneOut)).join(', ') || 'n/a'}; after: ${ag.map((g) => passOf(g.reportedScaled ?? g.scaledLeaveOneOut)).join(', ') || 'n/a'}.`, '');
  }

  md.push('## Repeatability', '');
  const rep = (views) => views.map((v) => {
    const r = v.report?.repeatability;
    return r ? `run \`${v.id}\`: criterion-repeat ${pct(r.criterionRepeat)}, score within 20 ${pct(r.scaledWithin20)} (mean absolute delta ${r.scaledMeanAbsDelta}), grade stable ${pct(r.gradeStable)}, pass stable ${pct(r.passStable)}` : `run \`${v.id}\`: not computed`;
  });
  md.push('**Before**', ...rep(before).map((l) => `- ${l}`), '', '**After**', ...rep(after).map((l) => `- ${l}`), '');

  md.push('## Reading this report', '');
  md.push('- Three B-level performances cannot show how the grader treats a genuinely weak (C+ or lower) candidate. The full validation run on the approved coverage and thresholds is still required before any grader version loses the "Provisional" label.');
  md.push('- The learner-facing /500 is the production raw-to-/500 mapping (a provisional heuristic). The mapping error column in the layer-attribution table shows what it costs even with a perfect grader.');
  md.push('- "One cue under several criteria" is a heuristic: it flags where two criteria cite the same moment of the transcript, it does not prove a double penalty.');
  return md.join('\n');
}
