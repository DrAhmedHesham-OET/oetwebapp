# AI Command Centre: runbooks

Written 13 Nov 2026 against the code and scripts in this repository (specification v2.1). These are procedures for the people who run the Command Centre
(Super Admins and the owner's operations contact). Where a step is an operations task on the production host, it is for the owner or their ops contact:
the repository's rules forbid coding agents from building, running containers or deploying by hand. Each runbook says what is built, and what is a
manual routine because nothing automatic exists for it.

Terms are explained in `03-ADMIN-USER-GUIDE.md`. Evidence for every claim is in `05-HANDOVER-CHECKLIST.md`.

---

## 1. Release and rollback of an agent bundle

A bundle is immutable. "Releasing" and "rolling back" only ever move a pointer (Draft, Staging or Production) and each move is audited with who, when and why.

**Release.**
1. An Editor creates a new **draft bundle** on the agent's page (Agents and bundles). Write release notes (they are shown in the compare view and the
   audit entry; the specification calls them readable release notes, F07).
2. Test it: a job pins the agent's staging bundle, or its draft bundle when nothing is staged; the Playground can add a draft bundle's prompt to the
   instructions. Use **Compare** against the current production bundle to see what changed field by field.
3. A Super Admin **promotes** it to Staging with a written reason. A planned agent cannot be promoted. A retired bundle cannot be promoted. The
   bundle's content hash is re-checked: a bundle whose content no longer matches its hash is refused.
4. After checks on staging, the Super Admin **promotes** the same bundle to Production. Production accepts only the bundle that is currently staged.

**Rollback (one action).** On the agent's page choose **Rollback** for Staging or Production and give a reason. The pointer swaps back to the previous
bundle at once; the bundle that was replaced becomes the new rollback target, so a second rollback undoes the first. Rollback refuses when there is no
earlier bundle, when it is retired, or when its hash no longer matches.

**What a release does and does not change.**
* Jobs already running keep the bundle they were created with. New jobs resolve the staging pointer.
* The live Writing Assessment and Speaking Live runtimes are **observe only**: promoting a bundle for them does not change what a candidate experiences.
  They adopt a pinned bundle only on your written release approval (owner decision D-02). Do not describe a promotion of those agents as a candidate-facing
  release.
* Deployments of the website and apps still go only through the repository's deploy pipeline.

---

## 2. Approving content, and overriding a review

**Normal approval (Super Admin).**
1. Open the version in Library and publishing. It must be `pass` or `pass_with_minor_findings`, from a review that was **not degraded**, with no open
   critical or high finding.
2. Read the low-priority comments shown at approval. They stay recorded with the approval.
3. **Approve.** The approval is bound to the exact content hash. If the asset is flagged as high-impact it needs a second approval from a *different*
   Super Admin: the same person cannot sign twice.
4. **Stage**, then **Publish** with at least one target. Publishing a new version replaces the one live version of the same asset. Every publish is
   audited with author, approver, time and target.

**Override (rare).**
1. An override is the only way to approve a version that is not a clean PASS (needs_revision, blocked, a degraded review, or open critical or high findings).
2. It needs a written reason of at least 20 characters. The reason is stored with the approval and in the audit log, and the set-aside findings become
   `overridden` with a labelled human adjudication each. The approval is permanently labelled as an override.
3. **It is never allowed** while a clinical error, wrong answer key, leaked hidden fact, unsupported clinical fact or missing listening evidence is open.
   Fix the content and review it again.
4. Routine: a Super Admin should read the overrides in the audit log (action `version.override_approved`) at least monthly. No automatic report exists.

**Unpublish or roll back an asset.** Open the where-used list first. It shows every mock or practice target containing the version; confirm you have read it,
give a reason, then unpublish or roll back to a chosen earlier version.

---

## 3. What a degraded or BLOCKED review means, and what to do

A review is **degraded** when a required reviewer role failed (no readable answer after one repair attempt, a timeout, a refusal, a missing role) or when
fewer different providers answered than the profile needs (Standard and Deep need at least two). A degraded review is always **BLOCKED** and can never
become a clean approval: the platform never lowers the review standard to make a result.

A version is also BLOCKED when the permitted correction loops are used up (a person must decide), when a review runs longer than `aicc.review.stale_minutes`
(for example the worker restarted: it is stopped, never left looking busy), or when the review switches or a provider were turned off after the review was queued.

**What to do.**
1. Open the review (Review centre > Reviews of this version). The run shows the reason, which roles completed, which failed and why, which providers
   answered, and the cost.
2. Find the cause: Operations > Providers and models (is the provider keyed, allowed, circuit open?), Operations > Errors and traces (which call failed
   and with what code), the Usage ledger.
3. Fix the cause (allow the provider on the Tunables page, restore the key on the AI providers page, wait for an outage to end, raise the timeout).
4. Then either: create a corrected **new version** (Library > new version; the parent is recorded), validate it and start a **new review** (the round number
   continues from the earlier reviews of the same lineage), or, only for a content decision that no machine can make, a Super Admin override (section 2).
5. Do not approve "around" a degraded review. If you must, use an override with a real reason; it stays visible forever.

---

## 4. Provider outage behaviour

| Where | What the code does | What you do |
| --- | --- | --- |
| A Playground call | A provider error or timeout is returned as the kind of failure only (`aicc_pg_call_failed` with the exception type, or `aicc_pg_timeout`); the provider's own message goes to the server log, never to the screen, because it can echo part of a request or a key. The failed call is in the usage ledger with its error code | Check Operations > Providers and models; try another allowed provider |
| A reviewer call | A bundle's review policy may name a **fallback** reviewer per role; it is tried when the first fails. When all fail, that role failed and the run is degraded and BLOCKED. A reviewer that returns unreadable output gets one bounded repair call, then counts as failed | Restore the provider and start a new review (section 3) |
| A job step | The step is retried up to `aicc.job.max_step_attempts`, then the step and the job are marked failed. The job **resumes from the failed step**; steps that already succeeded are not repeated | Fix the cause, then Resume on the Jobs tab |
| The platform provider circuit | After repeated failures the gateway's circuit for a provider can open and refuse calls until its open-until time; it shows on the provider board. The Claude Max route is always on and never opens | Fix the provider; the circuit closes after a successful probe call |
| The daily limit | A different refusal: `aicc_daily_cap_reached` | Raise `aicc.spend.daily_cap_usd` or wait for the next UTC day |

A fallback never silently reduces the standard: if the policy's fallback is on the same provider and diversity is lost, the review is degraded. There is no
automatic switch to a cheaper model for any Command Centre call; every provider and model is named by a person in a bundle, a Playground choice or a Tunables profile.

---

## 5. Backup and restore (AT-X8)

The Command Centre keeps everything in the platform's PostgreSQL database (16 tables prefixed `Aicc`: `AiccAgents`, `AiccReleaseBundles`,
`AiccEnvironmentPointers`, `AiccJobs`, `AiccJobSteps`, `AiccLedgerEntries`, `AiccAssets`, `AiccAssetVersions`, `AiccReviewRuns`, `AiccReviewerInputSnapshots`,
`AiccFindings`, `AiccAdjudications`, `AiccApprovals`, `AiccPublications`, `AiccAuditEntries`, `AiccDocuments`). The existing nightly backup is a full `pg_dump`, so it
already contains them. No Command Centre-specific backup job exists, and there is no in-app backup or restore. The procedures below are the repository's own
scripts in `scripts/backup/` and the "Disaster Recovery" section of `DEPLOYMENT.md`; they run in the `db-backup` sidecar on the production host.

**What the scripts do.**
* `postgres-backup.sh` (no arguments) runs on the sidecar's schedule (default 02:17 UTC daily). It writes a custom-format `pg_dump` to `/backups/oet-<timestamp>.dump`
  and an archive of the learner media to `/backups/oet-media-<timestamp>.tar.gz`; encrypts each with `gpg` (AES256) when `BACKUP_GPG_PASSPHRASE` is set; uploads
  to `BACKUP_S3_URL` when set; and prunes local copies older than `BACKUP_RETENTION_DAYS` (default 14). It refuses a dump under 1 KiB and removes partial files on
  any failure. Without a passphrase the files are stored in plaintext (a warning is printed): set it.
* `postgres-backup.sh --snapshot <label> [--table <name>]...` takes a one-off snapshot (`agent-snap-<label>-<timestamp>.dump`) after a free-disk check, verifies it with
  `pg_restore --list`, and keeps it for `AGENT_SNAPSHOT_RETENTION_DAYS` (default 30). Use it before any manual change to Command Centre tables, for example
  `--table 'public."AiccAuditEntries"'` (table names may contain only letters, digits, underscore, dot and double quote).
* `postgres-restore.sh` restores a dump into a **non-live** database. It requires `CONFIRM_RESTORE=YES` and a `BACKUP_FILE`; the target defaults to
  `<POSTGRES_DB>_restore_<timestamp>`; it refuses the live database unless `TARGET_DB` equals it **and** `RESTORE_INTO_LIVE=YES`; it decrypts a `.gpg` file with
  `BACKUP_GPG_PASSPHRASE`; it then runs `pg_restore --clean --if-exists --no-owner`.
* `media-restore-verify.sh` extracts a media archive into a **non-live** directory and refuses live media storage paths.

**The restore test to run before handover (AT-X8).** The owner or ops contact:
1. Confirm the nightly backup is healthy: the `db-backup` logs end with `[backup] ok:` and `[backup] media ok:` lines; nothing for 48 hours means the sidecar is not running.
2. Restore the latest database backup into a **non-production** database with `postgres-restore.sh` (command in `DEPLOYMENT.md`, "Restore procedure", step 3).
3. Point a temporary API at the restored database and check the four things the specification names: version history (asset versions present), assets,
   reviews (review runs and findings) and the audit log. On the restored copy open the Audit tab and press **Verify the chain**: it must report the chain intact
   with the same number of entries as production.
4. Verify the media archive with `media-restore-verify.sh`.
5. Drop the temporary database. Never restore into the live database as a test.
6. **Record it** in Operations > Governance records > Restore-test records (environment, what was restored, result, the four recovery checks, whether the chain verified,
   and where the evidence is) and add a **Backup record** for the backup used (when, what, where, who verified it). Both registers are append-only evidence.

Notes: the audit table's database trigger refuses row-level UPDATE and DELETE; a restore recreates it with the table. `pg_restore --clean` is for a restored test
copy only; do not run it against production outside the "Restore into live" procedure in `DEPLOYMENT.md`, which needs a maintenance window.

---

## 6. Provider billing reconciliation method (AT-G3)

The ledger (Usage ledger tab) is the Command Centre's record of its own calls: one entry per provider call with the job, asset and reviewer attribution.
**Estimated** is the platform's calculation from the usage the provider reported; **Actual** is shown only where a provider reported a charge. It is not the
provider's bill, and a chat or app subscription is never API usage.

**Method (monthly, and whenever spend looks wrong).**
1. Operations > Spend and reconciliation. Choose the range of days shown.
2. For each API provider, read the cost for the same UTC dates off the provider's own dashboard or invoice. For a daily check use one day; for a monthly check use
   the billing period (up to 366 days).
3. A Super Admin enters it with **Enter a provider statement figure** (provider code, first and last date, US dollars, where the figure came from). Use the **Enter
   statement** button on a day row to pre-fill a single-day comparison.
4. The screen shows the ledger total for that provider and those UTC dates (the provider's own charge when reported, otherwise the estimate), the difference in
   dollars and in percent of the statement, and a status: within tolerance, flagged unexplained or flagged explained. The tolerance is
   `aicc.ops.reconcile_tolerance_pct` (shipped 5 percent, the specification's gate).
5. A flagged difference needs a written explanation (**Explain**). Typical causes: calls on the same key from outside the Command Centre, a provider price change,
   provider reporting that lands a day late (compare a longer period), cached-token pricing, a failed call that the provider still billed, or a provider outage.
6. Keep the explanation honest: "unknown" is a valid explanation only until you investigate.

Limits: the platform prices calls from its own pricing table, so a provider price change needs the pricing updated for the estimate to track. Providers whose
dashboards do not report per-day cost cannot be compared per day.

---

## 7. Alert rules

There is **no automatic notification** (no email, chat or pager) from the Command Centre in this build. Alerts are visible on screen and a person must look. Suggested
routine: a Super Admin opens Operations once a day while paid features are on.

| Condition | Where it shows | Threshold | What to do |
| --- | --- | --- | --- |
| Spend against the daily limit | Operations > Spend and reconciliation > Spend alerts (the card is on the Operations tab only, not on the Overview) | 50, 75, 90, 100 percent of `aicc.spend.daily_cap_usd` (`aicc.ops.alert_ladder_pct`) | At 75: check what is running. At 100: calls are already refused; find the cause before raising the limit |
| No daily limit set | Same card: "no daily limit set" | n/a | Set `aicc.spend.daily_cap_usd` |
| A provider keeps failing | Provider board (circuit, failures in 24 h) | circuit open | Runbook 4 |
| Failed or blocked jobs | Operations > Errors and traces; Jobs tab; Overview counts | any | Resume from the failed step |
| Review stuck or degraded | Review centre | `aicc.review.stale_minutes` (120) | Runbook 3 |
| Statement difference | Operations > Reconciliation | above `aicc.ops.reconcile_tolerance_pct` | Runbook 6 |
| Backup silence | `db-backup` logs | 48 hours without an `ok` line (`DEPLOYMENT.md`) | Check the sidecar; owner or ops |
| Audit chain broken | Audit > Verify the chain (manual; no schedule exists) | any break | Runbook 8 |

---

## 8. Incident handling

For any incident: **contain, record, fix, report**. Record it in the audit trail by the normal actions (promotion, rollback, unpublish, a governance record) and keep a
short written note of who did what and when.

**A. Wrong or unsafe content is published.** Unpublish the version (read the where-used list; give a reason) or roll the asset back to an earlier approved version.
Record a candidate issue in Operations > Candidate issues, link the version, and when the bug is confirmed flag it for a regression case with its fixture text (the QA Lab does not read
candidate issues yet: a person then builds the regression case in the QA Lab from it). Then review which reviewer roles should have caught it (the QA Lab tracks reviewer misses and escapes).

**B. Runaway or unexpected spend.** Switch off `aicc.generation.enabled` and `aicc.review.enabled`, or lower `aicc.spend.daily_cap_usd`, on the Tunables page (applies within
about 20 seconds). Find the source in the Usage ledger (group by user, job, agent and provider). Cancel running jobs (Jobs tab). Reconcile with the provider (runbook 6).

**C. Candidate or personal data entered in the Playground.** The Playground's privacy gate blocks detectable patterns, but a name in free text cannot be detected. Nothing from a run is stored by
the Command Centre (only the ledger entry and an input fingerprint), but the text did reach the provider. Record it: add or check the provider in the
processor register, note the incident, ask the provider to delete the data where their terms allow, and tell the owner. Candidate material is allowed only when
anonymised **and** approved by a Super Admin. Payment-card-like and national-ID-like numbers are never allowed in the Playground, even with an approval. A self-approval (the approving
Super Admin requested it) needs a written reason of at least 30 characters and is flagged on the record and in the audit log.

**D. A provider key may be exposed.** The Command Centre never displays or returns keys. Rotate the key on the AI providers page, run the connection test, and
check the provider board shows the key present and the circuit closed.

**E. The audit chain does not verify.** Do not edit anything. Note the first broken sequence number the Audit tab reports. A break means a row was changed, removed or
inserted outside the application (the database trigger blocks row-level UPDATE and DELETE but cannot stop the database owner dropping the trigger or truncating
the table). Take a snapshot now (`--snapshot`), restore the latest backup into a non-production database (runbook 5) and compare the entries around the break. Escalate to the owner.

**F. Hidden patient facts or answer keys may have reached a candidate.** Unpublish the affected version immediately. Speaking hidden facts must never reach a candidate browser
or app: treat any report as critical, record a candidate issue, and keep the exact fixture text (without any candidate identity) for the regression case.

---

## 9. Data retention and consent

What the Command Centre stores, and for how long (nothing is purged automatically; the retention periods are policy that you record in the register):

| Data | Stored | Notes |
| --- | --- | --- |
| Playground input and output | **Not stored.** Only the ledger entry (provider, model, units, cost, latency, status) and a SHA-256 fingerprint of the input in the audit log | The output is shown once; saving a chosen output creates a draft asset by explicit action, and text that looks like personal data is refused |
| Usage ledger | Per call metadata | Append only in practice; reconcile against providers |
| Reviewer snapshots | The full input and output text of every reviewer call (for blindness audit, SIGN-04), Super Admin only | Holds the asset's text; keep candidate-derived text out of assets |
| Assets and versions | Immutable versions, never deleted, only archived | |
| Audit log | Append-only, hash-chained | Never deletable in the application |
| Candidate-data approvals | Fingerprint, the kinds of data found, the description, the consent basis, who decided and the expiry | Not the text |
| Candidate issues | The item, a description, notes, the resolution and the fixture text (documents of kind `candidate_issue`) | Personal data and candidate identifiers are refused, including in the fixture text |
| Governance records | Retention, processors, backups, restores | |

**Rules.** Candidate scripts, recordings and personal information must not feed the Playground or any dataset without consent, anonymisation and Super Admin
approval. There is no in-app deletion of Command Centre records and no automatic purge job in this build: a deletion would be an owner-approved operations task on the
database after a snapshot (runbook 5), and it must not touch the audit table. Enter the retention period for each data class in Operations > Governance records >
Retention policy register, list every third party in the Processor register (including the voice licence and consent position), and review both at least yearly.
