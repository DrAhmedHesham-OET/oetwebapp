# AI cost per operation — 7 Dec 2026

Owner directive (7 Dec 2026): no caps of any kind on what he can run. Lower the **price per operation** instead:
cheaper models where quality holds, fewer tokens per call, caching of anything repeated, no duplicate or re-run calls.

## What this change does

**1. No second paid review of unchanged content (AI Command Centre).**
A version is immutable, so a review that already completed on it covered exactly that text. `StartReviewAsync` now
refuses a second review of the same version and profile once one has completed, with `aicc_review_unchanged`, unless the
caller explicitly asks for a re-review (`ReviewRequest.ReReview`). Before this, a review could be started again from the
API (or after a stop) and paid the same reviewer roles a second time for the same answer.

- A stopped review (`status=failed`, result null) and a run that stopped because a fallback was withheld are not
  "completed", so resuming and restarting after a stop still work exactly as before.
- The QA lab creates a fresh asset and version per entry, so it is unaffected.
- The Review inbox already only offers Start review on `code_validated` versions; this closes the remaining path.

## Measured cost per operation before the change

Admin panel, 30 days to 7 Dec 2026, and the same day's own figures:

| feature | calls (30 d) | cost/call (30 d) | cost/call (7 Dec) |
| --- | --- | --- | --- |
| writing.grade (Sonnet 5) | 261 | $0.41 | $0.60 |
| writing.grade.review (ChatGPT Business subscription) | 298 | $0.24 notional | 152k tokens/call |
| speaking.grade (Sonnet 5) | 292 | $0.19 | $0.20 |
| admin.aicc.generate | 54 | $0.20 | $0.29 |
| admin.aicc.review | 71 | $0.19 | $0.06 |
| admin.aicc.simulate | 156 | $0.02 | $0.02 |

Day totals (UTC): 5 Dec $29.54, 6 Dec $16.29, 7 Dec $7.30 by 14:45.

## Still open, needs the owner's QA (no code change made)

Official letter and role-play marking run on Claude Sonnet 5 by his 28 Aug 2026 directive. The same call on
`claude-haiku-4-5-20251001` is roughly a tenth of the price. That is a route change, reversible in the route editor, and
it needs him to mark a handful of letters on the cheap model before it is trusted.
