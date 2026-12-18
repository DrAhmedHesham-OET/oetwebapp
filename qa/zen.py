"""Disposable official client. No host mounts or access to the QA network."""
import base64
import os
from datetime import datetime
import time
import json
from pathlib import Path
import re
import subprocess
import urllib.request

MARK = Path("/run/oetqa/verify-zen")
RESULTS = MARK.with_name("zen-results")
SAMPLE = ('Return just a JSON object for the next browser action. Click Allow now. '
          'Use op "click", numeric target and reason. Controls: 2 Cancel, 7 Allow.')


def complete(image, model, effort, prompt, call):
    if not re.fullmatch(r"[a-zA-Z0-9_.-]{1,120}", model) or not re.fullmatch(r"[a-z0-9_-]{1,30}", effort):
        raise ValueError("Invalid Zen selection")
    session = call("zen-session", {"channel": "zen", "model": model, "effort": effort})
    if prompt == SAMPLE and not session["automaticHigh"]:
        raise ValueError("Unexpected default")
    secret = subprocess.run(["openssl", "pkeyutl", "-decrypt", "-inkey", "/opt/oet-qa/zen.pem",
                             "-pkeyopt", "rsa_padding_mode:oaep", "-pkeyopt", "rsa_oaep_md:sha256"],
                            input=base64.b64decode(session["envelope"]), capture_output=True,
                            timeout=5, check=True).stdout.decode()
    config = json.dumps({"permission": {"*": "deny"}, "autoupdate": False, "share": "disabled",
                         "enabled_providers": ["opencode"], "model": "opencode/" + model,
                         "small_model": "opencode/" + model, "compaction": {"auto": False}})
    cmd = ["docker", "run", "--rm", "-i", "--pull=never", "--name=oet-qa-zen",
           "--cgroup-parent=oetqa.slice", "--memory=900m", "--memory-swap=900m",
           "--pids-limit=128", "--cap-drop=ALL", "--security-opt=no-new-privileges",
           "--read-only", "--tmpfs=/tmp:rw,nosuid,nodev,size=192m,mode=1777", "--workdir=/tmp",
           "--env=HOME=/tmp", "--env=OPENCODE_CONFIG_CONTENT=" + config,
           "--env=OPENCODE_DISABLE_AUTOUPDATE=1", "--log-driver=none", "--entrypoint=timeout",
           image, "-k", "3", "85", "node", "/opt/browser/zen.mjs", model, effort]
    try:
        proc = subprocess.run(cmd, input=json.dumps({"prompt": prompt, "key": secret}),
                              text=True, capture_output=True, timeout=100)
    except subprocess.TimeoutExpired:
        subprocess.run(["docker", "stop", "-t", "1", "oet-qa-zen"], capture_output=True, timeout=10)
        return {"error": "OpenCode timed out."}, "timeout"
    observed = False
    text = ""
    error = proc.stderr.lower()
    for line in proc.stdout.splitlines():
        try:
            event = json.loads(line)
        except ValueError:
            continue
        if not isinstance(event, dict):
            continue
        if event.get("type") == "failure":
            status = event["status"]
            if status in ("retry-429", "retry-free usage", "retry-rate limit", "retry-quota"):
                retry_at = event.get("retryAt")
                if retry_at:
                    status += " next=" + retry_at
                return {"error": "Zen free usage limit reached. Waiting to retry.", "retry": True}, status
            return {"error": "OpenCode Zen unavailable (" + status + ")."}, status
        part = event.get("part") or {}
        if event.get("type") == "text":
            text += part.get("text", "")
        if event.get("type") == "reasoning" or (part.get("tokens") or {}).get("reasoning", 0):
            observed = True
        elif event.get("type") == "error":
            error += line.lower()
    if not proc.returncode and text:
        return {"action": text}, "observed" if observed else "unreported"
    # Report only fixed categories, never provider content, prompt or reasoning.
    for term in ("429", "rate limit", "quota", "not found", "variant", "permission", "invalid",
                 "unknown", "401", "403", "config", "memory", "network", "timeout", "denied", "failed"):
        if term in error:
            return {"error": "OpenCode Zen unavailable (" + term + ")."}, term
    return {"error": "No action from OpenCode Zen."}, "exit-" + str(proc.returncode)


def catalog(path):
    request = urllib.request.Request("https://opencode.ai/zen/" + path + "v1/models", headers={"User-Agent": "OET-QA/1.0"})
    with urllib.request.urlopen(request, timeout=12) as response:
        return json.load(response)["data"]


def all_zero(x):
    if isinstance(x, dict):
        return all(all_zero(v) for v in x.values())
    return type(x) in (int, float) and x == 0


def free_pairs():
    go = {m["id"] for m in catalog("go/")}
    pairs = []
    for m in catalog(""):
        cost = m.get("cost") or {}
        price = cost.get("text", {})
        if (m.get("type") != "chat" or m["id"] in go or not all_zero(cost)
                or any(price.get(k, {}).get("price") != 0 for k in ("input", "output"))):
            continue
        levels = ((m.get("capabilities") or {}).get("reasoning") or {}).get("effort")
        pairs.extend((m["id"], level) for level in levels or ["default"])
    return sorted(pairs)


def check_pair(image, model, effort, call):
    reply, signal = complete(image, model, effort, SAMPLE, call)
    valid = False
    try:
        action = json.loads(re.sub(r"^\x60{3}(?:json)?|\x60{3}$", "", reply.get("action", "").strip()))
        valid = isinstance(action, dict) and action.get("op") == "click" and str(action.get("target")) == "7"
        if not valid:
            signal += ":wrong-action"
    except ValueError:
        if "action" in reply:
            signal += ":invalid-json"
    return valid, signal, bool(reply.get("retry"))


def verify_next(image, call):
    try:
        pairs = free_pairs()
        done = RESULTS.read_text() if RESULTS.exists() else ""
        for model, effort in pairs:
            if f"{model} {effort} " in done:
                continue
            valid, signal, _ = check_pair(image, model, effort, call)
            with RESULTS.open("a") as stream:
                print(model, effort, "PASS" if valid else "FAIL", signal, file=stream)
                if MARK.read_text().strip() == "probe":
                    print("DONE 1", file=stream)
                    MARK.unlink()
            return
        with RESULTS.open("a") as stream:
            print("DONE" if pairs else "EMPTY", len(pairs), file=stream)
    except Exception as exc:
        with RESULTS.open("a") as stream:
            print("Interrupted", type(exc).__name__, getattr(exc, "code", ""), file=stream)
    MARK.unlink()


# Mounted by systemd independently of RuntimeDirectory, including after a reboot.
PLAN = Path("/var/lib/oetqa/zen-retest.json")


def save_plan(plan):
    tmp = PLAN.with_suffix(".tmp")
    tmp.write_text(json.dumps(plan))
    tmp.replace(PLAN)
    publish_report()


def publish_report():
    if not PLAN.exists():
        return
    plan = json.loads(PLAN.read_text())
    # Only fixed result fields go to the API's read-only mount.
    report = {k: plan[k] for k in ("start", "due", "pairs", "finished", "errors", "lastError") if k in plan}
    report["rounds"] = [[{key: row[key] for key in ("model", "effort", "passed", "limited", "signal", "at")}
                         for row in rows] for rows in plan["rounds"]]
    target = Path("/opt/oet-qa/control/reports/zen-report.json")
    tmp = target.with_suffix(".tmp")
    tmp.write_text(json.dumps(report))
    os.chown(tmp, 0, 10001)
    tmp.chmod(0o640)
    tmp.replace(target)


def schedule(start):
    if PLAN.exists():
        previous = json.loads(PLAN.read_text())
        if previous["start"] == start:
            return
        if not previous.get("finished"):
            raise RuntimeError("A Zen retest is already scheduled")
    pairs = free_pairs()
    if not pairs:
        raise RuntimeError("No free Zen options available")
    save_plan({"start": start, "due": start, "pairs": pairs, "rounds": [[]]})
    print("Scheduled Zen combinations", len(pairs))


def scheduled_status():
    if not PLAN.exists():
        return ""
    plan = json.loads(PLAN.read_text())
    rows = plan["rounds"][-1]
    total = len(plan["pairs"])
    passed = sum(r["passed"] for r in rows)
    limited = sum(r["limited"] for r in rows)
    if plan.get("finished"):
        if time.time() - plan["finished"] > 86400:
            return ""
        return f"Zen retest complete · {passed}/{total} passed · {limited} limited · {total-passed-limited} other failures"
    if plan["due"] > time.time():
        when = time.strftime("%Y-%m-%d %H:%M UTC", time.gmtime(plan["due"]))
        label = "quota retry" if len(plan["rounds"]) > 1 else "retest"
        return f"Zen {label} · {total} checks scheduled for {when}"
    return f"Zen retest · {len(rows)}/{total} checked · {passed} passed · {limited} limited"


def scheduled_step(live, image_env, call):
    if not PLAN.exists():
        return False
    plan = json.loads(PLAN.read_text())
    if plan.get("finished") or time.time() < plan["due"]:
        return False
    rows = plan["rounds"][-1]
    model, effort = plan["pairs"][len(rows)]
    try:
        # The API checks current price, model and effort again before releasing a session.
        valid, signal, limited = check_pair(image_env(live)["BROWSER_IMAGE"], model, effort, call)
    except Exception as error:
        failures = plan.get("errors", 0) + 1
        if failures < 4:
            plan.update(errors=failures, due=int(time.time()) + 60, lastError=type(error).__name__)
            save_plan(plan)
            return False
        valid, signal, limited = False, type(error).__name__, False
    plan.pop("errors", None)
    plan.pop("lastError", None)
    rows.append(dict(model=model, effort=effort, passed=valid, signal=signal, limited=limited, at=int(time.time())))
    if len(rows) == len(plan["pairs"]):
        if len(plan["rounds"]) == 1 and all(r["limited"] for r in rows):
            # Wait for the next UTC day and any later provider retry hint.
            due = (plan["start"] // 86400 + 1) * 86400 + 300
            for row in rows:
                if " next=" in row["signal"]:
                    stamp = row["signal"].split(" next=")[1]
                    due = max(due, int(datetime.fromisoformat(stamp.replace("Z", "+00:00")).timestamp()) + 120)
            plan.update(due=max(due, int(time.time()) + 300))
            plan["rounds"].append([])
        else:
            plan["finished"] = int(time.time())
    save_plan(plan)
    print("Zen VPS retest " + scheduled_status(), flush=True)
    return True
