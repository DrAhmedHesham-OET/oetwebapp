"""Signed-out OpenCode runtime. No host mounts, account keys or access to the QA network."""
import json
from pathlib import Path
import re
import subprocess
import urllib.request

MARK = Path("/run/oetqa/verify-zen")
RESULTS = MARK.with_name("zen-results")
SAMPLE = ('Return just a JSON object for the next browser action. Click Allow now. '
          'Use op "click", numeric target and reason. Controls: 2 Cancel, 7 Allow.')


def complete(image, model, effort, prompt):
    if not re.fullmatch(r"[a-zA-Z0-9_.-]{1,120}", model) or not re.fullmatch(r"[a-z0-9_-]{1,30}", effort):
        raise ValueError("Invalid Zen selection")
    config = json.dumps({"permission": {"*": "deny"}, "autoupdate": False, "share": "disabled"})
    cmd = ["docker", "run", "--rm", "-i", "--pull=never", "--name=oet-qa-zen",
           "--cgroup-parent=oetqa.slice", "--memory=900m", "--memory-swap=900m",
           "--pids-limit=128", "--cap-drop=ALL", "--security-opt=no-new-privileges",
           "--read-only", "--tmpfs=/tmp:rw,nosuid,nodev,size=192m,mode=1777", "--workdir=/tmp",
           "--env=HOME=/tmp", "--env=OPENCODE_CONFIG_CONTENT=" + config,
           "--env=OPENCODE_DISABLE_AUTOUPDATE=1", "--log-driver=none", "--entrypoint=timeout",
           image, "-k", "3", "85", "node", "/opt/browser/zen.mjs", model, effort]
    try:
        proc = subprocess.run(cmd, input=prompt, text=True, capture_output=True, timeout=100)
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
        part = event.get("part") or {}
        if event.get("type") == "text":
            text += part.get("text", "")
        elif event.get("type") == "reasoning" or (part.get("tokens") or {}).get("reasoning", 0):
            observed = True
        elif event.get("type") == "error":
            error += line.lower()
    if not proc.returncode and text:
        return {"action": text}, "observed" if observed else "unreported"
    if proc.returncode == 46:
        tags = [t for t in ("429", "rate limit", "quota", "403", "401", "502", "503", "retry",
                              "certificate", "eacces", "erofs", "permission denied", "connection",
                              "service=llm", "session.created") if t in error.splitlines()]
        return {"error": "OpenCode timed out."}, "timeout-" + "-".join(tags)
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


def verify_next(image):
    try:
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
        done = RESULTS.read_text() if RESULTS.exists() else ""
        for model, effort in pairs:
            if f"{model} {effort} " in done:
                continue
            reply, signal = complete(image, model, effort, SAMPLE)
            valid = False
            try:
                action = json.loads(re.sub(r"^\x60{3}(?:json)?|\x60{3}$", "", reply.get("action", "").strip()))
                valid = isinstance(action, dict) and action.get("op") == "click" and str(action.get("target")) == "7"
            except ValueError:
                pass
            with RESULTS.open("a") as stream:
                print(model, effort, "PASS" if valid else "FAIL", signal, file=stream)
            if not valid and done.count(" FAIL timeout-") >= 1 and " PASS " not in done:
                MARK.unlink()
            return
        with RESULTS.open("a") as stream:
            print("DONE" if pairs else "EMPTY", len(pairs), file=stream)
    except Exception as exc:
        with RESULTS.open("a") as stream:
            print("Interrupted", type(exc).__name__, getattr(exc, "code", ""), file=stream)
    MARK.unlink()
