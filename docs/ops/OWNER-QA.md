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

Use the existing OpenCode Go provider in AI Providers. Keep Use balance disabled in OpenCode Console for subscription-only billing. The latest Flash alias follows its catalog version. QA does not change other AI routes. Owner QA settings under All backend tunables control pause, model, effort, timeouts, retries, retention and host headroom. No other provider should receive these requests.

The default model is `deepseek-v4.1-flash` with High reasoning. The signed release receipt checks for a recent worker heartbeat and a configured Go route. It makes no paid request. A configured route alone cannot establish subscription entitlement or remaining allowance.

The QA service and its test containers share a single 1.5 CPU and 4 GiB limit, with swap disabled. The worker checks every 20 seconds and runs at most one job. By default it waits through deployments and requires 6 GiB available memory, 5 GiB free disk, CPU pressure below 20% and memory pressure below 5% before starting. CPU pressure is the share of time work waits for a CPU. If the server comes under pressure mid-run, the worker removes the private stack and queues another attempt. The default retry delay is 10 minutes.

The protected packaging workflow deploys a separate systemd unit and private Compose project. It generates a local worker credential readable by the API on the serving host. Neither browser nor sandbox receives that credential. Only the fixed host launcher can start the stack. Docker must use systemd and cgroup v2. The worker reserves no testing containers between runs. If unavailable, pending work remains stored. Pause holds approved requests. Reinstall by dispatching Package owner QA runtime through the ship window.

The sandbox uses the serving images with a fresh development database, real first-party authentication, generated credentials and demo data. It has no production volumes or public ports. Payment sandbox responses, simulated AI grading, a private email inbox and SMS fallback replace external services. Checks requiring unavailable fixtures must be marked blocked. A browser screenshot and text excerpts are evidence, never a production payment or grading certification. Only an owner-approved fix session can edit code.

An admin check inside the sandbox has six sample pending requests and one cancelled request. Actions on those rows stay in the disposable database. No second worker starts inside the copy.

## Acceptance

Verify a non-owner cannot read results or change decisions. Submit a learner request and a desktop/mobile request, select both, confirm a newly arriving request stays pending, then close the tab. Confirm results retain the actual release and evidence. Cancel another pending request and stop a running one. Verify repeated intake and expired leases do not duplicate work. Exercise a known incorrect fixture expectation and check one pending repair appears in Agent Console. Confirm the selected release, memory and CPU ceilings, deferred work under pressure and automatic disposal before declaring acceptance.
