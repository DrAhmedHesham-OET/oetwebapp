/**
 * OET Listening section model.
 *
 * The real OET Listening exam has five forward-only sections:
 *   A1 → A2 → B → C1 → C2
 *
 * Audio integrity (owner directive 2026-06-27): in EVERY mode the audio is
 * non-pausable: once a section's audio starts it plays start-to-end with no
 * pause / scrub / replay. That is also what the official computer-based
 * delivery does. The audio starts by itself and cannot be paused or replayed.
 *
 * Timing (measured on the official computer-based sample tests, Medicine on
 * 11 Dec 2026 and Nursing on 12 Dec 2026, same recordings): a section's audio
 * starts the moment the section opens, so there is no pre-audio reading
 * window, and the candidate keeps whatever is left of the section's own clock
 * to check answers. The delivery states it: "Part A: After completing each
 * section, use any remaining time to check your answers", the same for Part C,
 * and Part B has no end-of-part review.
 *
 * Forward-only lock rule:
 *   Once a section's audio ends the player advances and that section is
 *   permanently locked. There is no way to return.
 *
 * Part B audio authoring rule:
 *   Each of the six Part B extracts is ~40 seconds (NOT 1 minute).
 */

export type ListeningSectionCode = 'A1' | 'A2' | 'B' | 'C1' | 'C2';

export const LISTENING_SECTION_SEQUENCE: ListeningSectionCode[] = ['A1', 'A2', 'B', 'C1', 'C2'];

// Post-audio review windows in seconds: the remainder of each official section
// clock once its audio has played. That remainder is the checking time the
// delivery leaves the candidate, and the section advances when it runs out,
// which is what happens there when the section clock reaches zero.
//   A1: 8:00 clock, 5:06 audio -> 2:54
//   A2: 8:00 clock, 4:19 audio -> 3:41
//   B : 10:00 clock, six extracts played question by question, no review
//   C1: 10:00 clock, 6:51 audio -> 3:10
//   C2: 10:00 clock, 6:16 audio -> 3:44
export const LISTENING_REVIEW_SECONDS: Record<ListeningSectionCode, number> = {
  A1: 174,
  A2: 221,
  B: 0,
  C1: 189,
  C2: 224,
};

/**
 * Pre-audio reading window, in seconds. The official computer-based delivery
 * has none: in every part the audio starts as soon as the section opens. All
 * values are 0, so the player skips the preview phase and goes straight to the
 * audio. The map stays so the preview code path, its admin window and
 * strict-resume hydration keep working without branching.
 */
export const LISTENING_PREVIEW_SECONDS: Record<ListeningSectionCode, number> = {
  A1: 0,
  A2: 0,
  B: 0,
  C1: 0,
  C2: 0,
};

export const LISTENING_PREVIEW_LABEL = 'Reading time';

export const LISTENING_SECTION_LABEL: Record<ListeningSectionCode, string> = {
  A1: 'Part A — Extract 1',
  A2: 'Part A — Extract 2',
  B: 'Part B — Workplace extracts',
  C1: 'Part C — Extract 1',
  C2: 'Part C — Extract 2',
};

export const LISTENING_SECTION_SHORT_LABEL: Record<ListeningSectionCode, string> = {
  A1: 'A1',
  A2: 'A2',
  B: 'B',
  C1: 'C1',
  C2: 'C2',
};

/**
 * Normalise an authored `partCode` to one of the 5 canonical section codes.
 * Accepts both granular codes (`A1`, `A2`, `C1`, `C2`) and legacy wide codes
 * (`A`, `C`, `B`). Legacy `A` and `C` items use their authoritative question
 * number when available, with an even split only as a compatibility fallback.
 */
export function computeListeningSectionMap<T extends { id: string; partCode: string; number: number }>(
  questions: readonly T[],
): Map<string, ListeningSectionCode> {
  const map = new Map<string, ListeningSectionCode>();
  const legacyA: T[] = [];
  const legacyC: T[] = [];

  const sectionForQuestionNumber = (number: number): ListeningSectionCode | undefined => {
    if (number >= 1 && number <= 12) return 'A1';
    if (number >= 13 && number <= 24) return 'A2';
    if (number >= 25 && number <= 30) return 'B';
    if (number >= 31 && number <= 36) return 'C1';
    if (number >= 37 && number <= 42) return 'C2';
    return undefined;
  };

  for (const q of questions) {
    const raw = (q.partCode ?? '').toString().toUpperCase().trim();
    if (raw === 'A1' || raw === 'A2' || raw === 'B' || raw === 'C1' || raw === 'C2') {
      map.set(q.id, raw);
      continue;
    }
    if (raw.startsWith('A')) {
      const numbered = sectionForQuestionNumber(q.number);
      if (numbered === 'A1' || numbered === 'A2') map.set(q.id, numbered);
      else legacyA.push(q);
      continue;
    }
    if (raw.startsWith('C')) {
      const numbered = sectionForQuestionNumber(q.number);
      if (numbered === 'C1' || numbered === 'C2') map.set(q.id, numbered);
      else legacyC.push(q);
      continue;
    }
    // Missing/unknown legacy codes can still be recovered from the official
    // question-number ranges. Keep the historical Part B fallback only when
    // the number itself cannot identify a Listening section.
    map.set(q.id, sectionForQuestionNumber(q.number) ?? 'B');
  }

  const splitAndAssign = (items: T[], first: ListeningSectionCode, second: ListeningSectionCode) => {
    const sorted = [...items].sort((a, b) => a.number - b.number);
    const mid = Math.ceil(sorted.length / 2);
    sorted.forEach((q, idx) => map.set(q.id, idx < mid ? first : second));
  };

  splitAndAssign(legacyA, 'A1', 'A2');
  splitAndAssign(legacyC, 'C1', 'C2');

  return map;
}

export function groupQuestionsBySection<T extends { id: string; partCode: string; number: number }>(
  questions: readonly T[],
): Record<ListeningSectionCode, T[]> {
  const sectionMap = computeListeningSectionMap(questions);
  const groups: Record<ListeningSectionCode, T[]> = {
    A1: [],
    A2: [],
    B: [],
    C1: [],
    C2: [],
  };
  for (const q of questions) {
    const code = sectionMap.get(q.id) ?? 'B';
    groups[code].push(q);
  }
  for (const code of LISTENING_SECTION_SEQUENCE) {
    groups[code].sort((a, b) => a.number - b.number);
  }
  return groups;
}

/**
 * Part C is two sequential audio extracts (C1 = Q31–36, C2 = Q37–42) presented
 * to the candidate as ONE Q31–Q42 workspace, so the visible card list spans more
 * than the extract whose audio is currently playing.
 *
 * Returns the index within `workspace` of the LAST question owned by the active
 * sub-section — the card the audio boundary sits on. That card is the furthest
 * one reachable with a plain "Next Question" and the one that must offer the
 * sub-section transition instead; any card past it belongs to a later extract and
 * cannot be shown without switching the audio first.
 *
 * Falls back to the final workspace index when every card belongs to the active
 * section, which keeps non-Part-C sections behaving exactly as before.
 */
export function workspaceBoundaryIndex(
  workspace: readonly { id: string }[],
  ownedIds: ReadonlySet<string>,
): number {
  for (let index = workspace.length - 1; index >= 0; index -= 1) {
    if (ownedIds.has(workspace[index].id)) return index;
  }
  return workspace.length - 1;
}

/**
 * Mirror of {@link workspaceBoundaryIndex} for the lower edge: the index of the
 * FIRST question owned by the active sub-section. Cards before it belong to an
 * extract that has already been locked (Part C: Q31–Q36 once Extract 2 is
 * active) and must stay unreachable. Returns 0 when nothing is locked.
 */
export function workspaceFloorIndex(
  workspace: readonly { id: string }[],
  ownedIds: ReadonlySet<string>,
): number {
  const index = workspace.findIndex((question) => ownedIds.has(question.id));
  return index < 0 ? 0 : index;
}

export function formatReviewSeconds(remaining: number): string {
  const safe = Math.max(0, Math.floor(remaining));
  const m = Math.floor(safe / 60);
  const s = safe % 60;
  return `${m.toString().padStart(2, '0')}:${s.toString().padStart(2, '0')}`;
}
