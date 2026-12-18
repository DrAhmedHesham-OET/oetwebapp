"""Fixed host launcher. Model responses never select images, arguments, mounts, or destinations."""
import contextlib
import http.client
import ipaddress
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
import threading
import time
import urllib.request
from zen import complete, verify_next, scheduled_status, scheduled_step, publish_report

ROOT = Path("/opt/oet-qa")
DEPLOY = Path("/opt/oetwebapp/.deploy")
LIVE = DEPLOY / "live-release.env"
MARKER = DEPLOY / "qa-rollout"
BASE = ["docker", "compose", "--project-name", "oet-qa", "-f", str(ROOT / "compose.yml")]
DEVNULL = subprocess.DEVNULL


def read_values(path):
    return dict(line.split("=", 1) for line in path.read_text().splitlines() if "=" in line)


def serving():
    live = read_values(LIVE)
    if live["ACTIVE_SLOT"] not in ("blue", "green") or not re.fullmatch("[a-f0-9]{40}", live["RELEASE_SHA"]):
        raise ValueError("Invalid serving proof")
    return live


def call(path, data):
    slot = serving()["ACTIVE_SLOT"]
    network = subprocess.check_output(["docker", "inspect", "--format", "{{json .NetworkSettings.Networks}}",
                                       "oet-api-" + slot], timeout=5, stderr=DEVNULL)
    address = ipaddress.ip_address(next(item["IPAddress"] for item in json.loads(network).values() if item["IPAddress"]))
    if not address.is_private:
        raise ValueError("Unexpected API network")
    key = (ROOT / "control/worker.key").read_text().strip()
    with contextlib.closing(http.client.HTTPConnection(str(address), 8080, timeout=150 if path == "action" else 12)) as client:
        client.request("POST", "/internal/owner-qa/" + path, json.dumps(data).encode(),
                       {"Host": "api.oetwithdrhesham.co.uk", "Content-Type": "application/json",
                        "X-Forwarded-Proto": "https", "X-OET-QA-Worker": key})
        reply = client.getresponse()
        if reply.status == 409:
            raise InterruptedError("Lease ended")
        if reply.status != 200:
            raise RuntimeError("QA API HTTP " + str(reply.status))
        return json.load(reply)


def idle_cores():
    def sample():
        line = Path("/proc/stat").read_text().splitlines()[0].split()
        return int(line[4]), int(line[8]), time.monotonic()
    before = sample()
    time.sleep(2)
    after = sample()
    return (after[0] - before[0] - max(0, after[1] - before[1])) / ((after[2] - before[2]) * os.sysconf("SC_CLK_TCK"))


def capacity(settings, running=False):
    try:
        if MARKER.exists() and time.time() - MARKER.stat().st_mtime < 1200:
            return "Waiting for deployment"
        slice_path = Path("/sys/fs/cgroup/oetqa.slice")
        cpu, period = (slice_path / "cpu.max").read_text().split()
        if (int(cpu) / int(period) > 1.5 or int((slice_path / "memory.max").read_text()) > 4294967296
                or int((slice_path / "memory.swap.max").read_text()) != 0):
            return "QA resource limits unavailable"
        if shutil.disk_usage("/var/lib/docker").free < 5 * 1024**3:
            return "Waiting for disk space"
        ram = int(re.search(r"MemAvailable:\s+(\d+)", Path("/proc/meminfo").read_text())[1]) // 1024
        if ram < (settings["freeRam"] - (4096 if running else 0)):
            return "Waiting for available memory"
        for resource, limit in (("cpu", settings["pressure"]), ("memory", 5)):
            pressure = Path("/proc/pressure/" + resource).read_text()
            if float(re.search(r"some avg10=([\d.]+)", pressure)[1]) >= limit:
                # PSI counts throttled neighbours even when several CPUs are idle.
                # Require sustained headroom for the full QA quota plus one spare CPU.
                if resource == "cpu" and min(idle_cores(), idle_cores()) >= 2.5:
                    continue
                return "Waiting for lower " + resource + " pressure"
        return ""
    except (OSError, ValueError, KeyError, TypeError):
        return "Waiting for server resource measurements"


def image_env(live):
    config = read_values(ROOT / "images")
    config.update({key: live[key] for key in ("WEB_IMAGE", "API_IMAGE")})
    for name, ref in config.items():
        if not re.fullmatch("[a-z0-9./_-]+@sha256:[0-9a-f]{64}", ref):
            raise ValueError("Unpinned " + name)
    return dict(config, PATH="/usr/local/bin:/usr/bin:/bin", PG_SECRET=secrets.token_hex(32),
                ACCESS_SECRET=secrets.token_hex(48), REFRESH_SECRET=secrets.token_hex(48))


def compose(env, *args, **kwargs):
    return subprocess.run(BASE + list(args), env=env, stdin=DEVNULL, stdout=DEVNULL,
                          stderr=DEVNULL, timeout=kwargs.get("timeout", 60), check=True)


def cleanup(env):
    # Only the fixed, disposable project. No named or production volumes are removed.
    with contextlib.suppress(subprocess.CalledProcessError):
        subprocess.run(["docker", "stop", "-t", "2", "oet-qa-browser"], timeout=10, check=True, stdout=DEVNULL, stderr=DEVNULL)
    compose(env, "--profile", "browser", "down", "--timeout", "4", "--remove-orphans")


def run(live, settings, job):
    lease = job["lease"]
    progress = ["Preparing isolated database"]
    group = Path("/sys/fs/cgroup/oetqa.slice")
    def cpu():
        return int((group / "cpu.stat").read_text().split("usage_usec ")[1].split()[0])
    start, initial = time.monotonic(), cpu()
    peak = [int((group / "memory.current").read_text())]
    def sample():
        while not stop.wait(0.25):
            peak[0] = max(peak[0], int((group / "memory.current").read_text()))
    stop = threading.Event()
    interrupted = []
    deadline = time.monotonic() + int(settings["minutes"]) * 60
    result = {"outcome": "blocked", "detail": "Private app startup failed. Check the QA runtime."}
    env = image_env(live)

    with tempfile.TemporaryDirectory(dir="/run/oetqa") as tmp:
        env["QA_TEMP"] = tmp
        folder = Path(tmp)
        cleanup(env)
        for name in ("fixtures", "tls", "mailbox"):
            path = folder / name
            path.mkdir()
            path.chmod(0o755)
        os.chown(folder / "mailbox", 10001, 10001)
        pwd = folder / "fixtures/password"
        pwd.write_text("Test!" + secrets.token_hex(32))
        pwd.chmod(0o444)
        subprocess.run(["openssl", "req", "-newkey", "rsa:2048", "-nodes", "-x509", "-days", "1",
                        "-subj", "/CN=app.oetwithdrhesham.co.uk", "-addext",
                        "subjectAltName=DNS:app.oetwithdrhesham.co.uk,DNS:api.oetwithdrhesham.co.uk",
                        "-keyout", tmp + "/tls/key.pem", "-out", tmp + "/tls/cert.pem"],
                       check=True, timeout=10, stderr=DEVNULL)
        (folder / "tls/cert.pem").chmod(0o444)

        def watch():
            while not stop.wait(8):
                try:
                    hold = capacity(settings, True)
                    if serving() != live or hold:
                        interrupted.append(("queued", hold or "Waiting for the new release"))
                    elif time.monotonic() > deadline:
                        interrupted.append(("blocked", "The run reached its time limit"))
                    else:
                        call("heartbeat", {"lease": lease, "detail": progress[0]})
                        continue
                except Exception:
                    interrupted.append(("queued", "Run paused or lease lost"))
                with contextlib.suppress(Exception):
                    cleanup(env)
                return

        monitor = threading.Thread(target=watch, daemon=True)
        threading.Thread(target=sample, daemon=True).start()
        monitor.start()
        try:
            progress[0] = ("Selecting latest DeepSeek Flash High on Go" if job.get("channel", "auto") == "auto"
                           else "Selecting the saved QA model")
            label = job["model"]
            with contextlib.suppress(OSError, ValueError, KeyError, AttributeError, TypeError, http.client.HTTPException):
                request = urllib.request.Request("https://opencode.ai/zen/go/v1/models", headers={"User-Agent": "OET-QA/1.0"})
                with urllib.request.urlopen(request, timeout=8) as response:
                    catalog = json.load(response)["data"]
                allowed = job.get("allowed") or []
                choices = []
                for m in catalog:
                    key = m.get("id", "")
                    version = re.fullmatch(r"deepseek-v([0-9]+(?:\.[0-9]+)*)-flash", key)
                    if not version or (allowed and key not in allowed):
                        continue
                    efforts = m.get("capabilities", {}).get("reasoning", {}).get("effort")
                    if efforts and "high" not in efforts:
                        continue
                    canonical = m.get("canonical_id", "")
                    suffix = " (" + canonical + ")" if re.fullmatch(r"deepseek/[a-z0-9.-]+", canonical) else ""
                    choices.append((tuple(map(int, version[1].split("."))), key + suffix))
                if choices and job.get("channel", "auto") == "auto":
                    label = max(choices)[1]
            if job.get("channel") == "zen":
                label += " (Zen Free)"
            call("heartbeat", {"lease": lease, "detail": progress[0], "model": label})
            if interrupted:
                raise InterruptedError()
            progress[0] = "Starting private app"
            try:
                compose(env, "up", "--no-build", "--pull", "never", "-d", "--wait", "--wait-timeout", "200", timeout=220)
            except subprocess.CalledProcessError:
                logs = subprocess.run(BASE + ["logs", "--no-color", "--tail", "120", "api", "db"],
                                      env=env, capture_output=True, text=True, timeout=10).stdout
                codes = re.findall(r"(?:[A-Za-z.]+Exception|[0-9A-Z]{5}: )", logs)
                progress[0] += " " + " ".join(dict.fromkeys(codes))[:160]
                raise
            progress[0] = "Opening the private app"
            if interrupted:
                raise InterruptedError()
            with subprocess.Popen(BASE + ["run", "--name", "oet-qa-browser", "--rm", "-T", "--no-deps", "--pull", "never", "browser"],
                                  env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=DEVNULL, text=True) as proc:
                try:
                    def send(payload):
                        proc.stdin.write(json.dumps(payload) + "\n")
                        proc.stdin.flush()

                    send({"mobile": job["mobile"], "sha": job.get("sha")})
                    while not interrupted:
                        message = json.loads(proc.stdout.readline(3000000))
                        progress[0] = str(message.get("detail", ""))[:250]
                        if "outcome" in message:
                            result = {k: message[k] for k in ("outcome", "detail", "checks", "image") if k in message}
                            break
                        reply = call("action", {"lease": lease, "snapshot": message["snapshot"], "detail": progress[0]})
                        if "zen" in reply:
                            request = reply["zen"]
                            reply, _ = complete(env["BROWSER_IMAGE"], request["model"], request["effort"], request["prompt"], call)
                        send(reply)
                finally:
                    proc.terminate()
        except Exception as error:
            result["detail"] = progress[0].split(" · ")[0] + " interrupted (" + type(error).__name__ + ")"
            print("QA interrupted at", progress[0].split(" · ")[0][:20], type(error).__name__, flush=True)
        finally:
            stop.set()
            monitor.join(timeout=75)
            cleanup(env)
        if interrupted or live != serving():
            code, note = interrupted[0] if interrupted else ("queued", "Waiting for new release")
            result = {"outcome": code, "detail": note}
        elapsed = time.monotonic() - start
        cores = (cpu() - initial) / 1000000 / elapsed
        result["detail"] += f" | QA usage {elapsed:.0f}s, {cores:.3f} average CPUs, {peak[0]/1048576:.1f} MiB sampled peak"
        call("finish", dict(result, lease=lease))


def main():
    publish_report()
    if scheduled_status():
        print("Zen VPS retest " + scheduled_status(), flush=True)
    settings = None
    clean = False
    last_status = None
    while True:
        try:
            live = serving()
            if not clean:
                cleanup(dict(image_env(live), QA_TEMP="/run/oetqa"))
                clean = True
            wait = capacity(settings) if settings else "Checking resources"
            settings = call("poll", {"release": live["RELEASE_SHA"], "detail": wait or scheduled_status() or "QA worker ready",
                                     "ready": not wait})
            status = "QA connected: " + (wait or "ready")
            if status != last_status:
                print(status, flush=True)
                last_status = status
            if settings.get("job"):
                clean = False
                run(live, settings, settings["job"])
                clean = True
                continue
            if not wait and not settings.get("paused") and Path("/run/oetqa/verify-zen").exists():
                verify_next(image_env(live)["BROWSER_IMAGE"], call)
                time.sleep(3)
                continue
            if not wait and not settings.get("paused") and scheduled_step(live, image_env, call):
                time.sleep(3)
                continue
        except Exception as error:
            reason = str(error) if re.fullmatch(r"QA API HTTP [0-9]{3}", str(error)) else type(error).__name__
            status = "QA worker unavailable: " + reason
            if status != last_status:
                print(status, flush=True)
                last_status = status
        time.sleep(20)


if __name__ == "__main__":
    main()
