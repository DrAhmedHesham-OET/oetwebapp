# Owner QA

Open Admin > QA. Pending work costs no model calls. Select individual rows or all matching requests, then Allow. The next approved job starts when the serving release contains its commit and server capacity permits. Closing the tab does not stop a job. Stop cancels the job and invalidates the worker lease. Rerun creates a fresh pending request.

The three tabs count pending decisions, approved or running work, and completed requests. Completed includes cancelled and blocked work. Open a row to see the request, decision, tested revision, model, steps, quoted evidence and any retained screenshot. A failed check adds a pending item in Agent Console. Review it there before starting a repair. Blocked means the browser could not establish the result.

## Intake

Every main change that affects the web app should include these commit trailers, with synthetic examples only.

```text
QA-Agent: Codex
QA-Role: learner
QA: Start a reading test, save an answer and reload.
QA-Expected: The saved answer remains selected. An unanswered item remains blank.
```

Include QA-Fix with the original UUID for a repair. The Agent Console retains the trailers on squash. The inbox uses commit identity to deduplicate. A missing note falls back to title and affected files. An uncommitted edit cannot generate a request. The signed metadata workflow replays skipped commits after promotion. Run Register web changes manually to reconcile after a prolonged outage. It cannot allow, run or delete anything.

## Operation

In Admin > QA select a model and its reasoning level, then Save. Changes apply to all new attempts. Active runs retain their original choice. Default means the model offers no effort selector. Refresh checks the live catalogs now. While the dashboard is visible the list also refreshes every five minutes. A missing model or effort needs a new selection. The worker never substitutes a paid Zen model.

The existing OpenCode account supplies the key. Keep Use balance disabled in OpenCode Console for subscription-only billing. QA sends Go selections through the gateway. Distinct zero-price Zen models use the [official OpenCode client](https://opencode.ai/docs/console/models/) in a separate disposable container. If a model becomes available on Go, its Go entry takes priority. In Settings > All backend tunables, Owner QA controls pause, timeouts, retries, retention and host headroom.

The API checks Zen pricing and effort before each step and seals the account key to the launcher's public key. The launcher uses stdin to deliver the prompt and key to the disposable client container. OpenCode refreshes its catalog, checks the requested model and variant and serves on loopback with tools denied. No port is published. The browser never receives the key. A free usage limit queues the approved request for retry. No paid Zen fallback is configured.

The [official client check](https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50254577382) attempted 22 combinations across nine Zen models. All 22 reported the free usage limit before returning a browser action. Automatic Latest DeepSeek Flash with High reasoning was confirmed on each check. To repeat after the provider allows free calls, the repository owner can dispatch Package owner QA runtime on main with verify_zen enabled. This reinstalls the worker, so use an idle window. The worker performs the checks sequentially. A pass requires the selected provider and model and a click on the synthetic Allow control. Observed means the provider reported reasoning activity, without recording any reasoning text.

On 18 December 2026 the [owner gateway check](https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50228580977) returned the correct synthetic action on Beam Contributor (low, medium, high, xhigh, max), SubQ Savant 1.4 Free (low, high, max) and Iceman Contributor Free (default). All eight explicit levels reported reasoning activity. Zen requests returned 429 and subsequent efforts hit cooldowns. The job timed out during retries. A [follow-up check](https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235236885) confirmed automatic Flash with High before and after Beam High.

Automatic mode chooses the latest standard DeepSeek Flash version offering High reasoning, with `deepseek-v4.1-flash` as the fallback alias if the catalog cannot be reached. The signed release receipt checks worker and Go configuration without a paid request.

The service and its containers share 1.5 CPUs and 4 GiB with swap disabled. One job runs at a time. The worker checks every 20 seconds and waits through deployments. Defaults require 6 GiB available RAM, 5 GiB free disk and memory pressure below 5%. At CPU pressure of 20% or above, two samples must each show at least 2.5 idle CPUs after steal time. When headroom runs low the worker removes the private stack and queues another attempt. The default retry delay is 10 minutes.

The protected packaging workflow deploys a separate systemd unit and private Compose project. It generates a local worker credential readable by the API on the serving host. Neither browser nor sandbox receives that credential. Only the fixed host launcher can start the stack. Docker must use systemd and cgroup v2. The worker reserves no testing containers between runs. If unavailable, pending work remains stored. Pause holds approved requests. Reinstall by dispatching Package owner QA runtime through the ship window.

The sandbox uses the serving images with a fresh development database, real first-party authentication, generated credentials and demo data. It has no production volumes or public ports. Payment sandbox responses, simulated AI grading, a private email inbox and SMS fallback replace external services. Checks requiring unavailable fixtures must be marked blocked. A browser screenshot and text excerpts are evidence, never a production payment or grading certification. Only an owner-approved fix session can edit code.

An admin check inside the sandbox has six sample pending requests and one cancelled request. Actions on those rows stay in the disposable database. No second worker starts inside the copy.

## Acceptance

For a one-time unattended Zen check, the repository owner can set `zen_after` on Package owner QA runtime to the earliest start time in Unix seconds (UTC). The VPS stores the free model and effort list, schedule and sanitized results in `/var/lib/oetqa/zen-retest.json`. The enabled worker resumes on boot and checks one pair at a time when idle. The dashboard shows progress and the final count for 24 hours. The service waits during deployments, pauses and resource pressure. If all pairs hit free usage limits it makes one more pass after 00:05 UTC on the following day or later if required by the provider. A repeat deployment with the same timestamp does not reset progress.

On 18 December 2026 the owner-authorized first request exercised the isolated thank-you page. The first queue inspection caught a missing TikTok Purchase mapping. After correction, the [rerun](https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50222536961) verified one browser event with the simulated order's shared ID and no event for the ineligible order. It ran for 102 seconds at 0.884 CPUs on average and peaked at 1,608 MiB sampled every 250 ms. These figures cover the private QA slice. The test did not send a live purchase.

The [settings readback](https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50224260844) found 30 Go chat models and 9 additional zero-price Zen models, with 12 free choices overall. Automatic mode with High reasoning persisted after saving. Counts vary as the provider catalog changes. The one-time workflow was retired after verification.

Verify a non-owner cannot read results or change decisions. Submit a learner request and a desktop/mobile request, select both, confirm a newly arriving request stays pending, then close the tab. Confirm results retain the actual release and evidence. Cancel another pending request and stop a running one. Verify repeated intake and expired leases do not duplicate work. Exercise a known incorrect fixture expectation and check one pending repair appears in Agent Console. Confirm the selected release, memory and CPU ceilings, deferred work under pressure and automatic disposal before declaring acceptance.
