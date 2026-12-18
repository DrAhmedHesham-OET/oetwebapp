#!/usr/bin/env bash
set -euo pipefail
umask 077
image=$1
[[ "$image" =~ ^ghcr.io/[a-z0-9_-]+/oetwebapp-owner-qa@sha256:[a-f0-9]{64}$ ]]
[[ "$PWD" =~ ^/tmp/oetqa\.[[:alnum:]]+$ ]]
test -f /sys/fs/cgroup/cgroup.controllers
test "$(docker info --format '{{.CgroupDriver}}')" = systemd
command -v python3 openssl systemctl >/dev/null
export DOCKER_CONFIG="$PWD/registry"
mkdir -m 700 "$DOCKER_CONFIG"
trap 'rm -f "$DOCKER_CONFIG/config.json"; rmdir "$DOCKER_CONFIG" || true' EXIT
docker login ghcr.io --username "$2" --password-stdin
pull_image() {
  if [[ "$1" == *@sha256:* ]] && docker image inspect "$1" >/dev/null 2>&1; then return 0; fi
  for delay in 0 5 15 30 60; do
    sleep "$delay"
    if docker pull -q "$1"; then return 0; fi
  done
  return 1
}
pull_image "$image"
pull_image nginx:stable-alpine
pull_image pgvector/pgvector:pg17
{
  echo "BROWSER_IMAGE=$image"
  echo "DB_IMAGE=$(docker image inspect --format '{{index .RepoDigests 0}}' pgvector/pgvector:pg17)"
  echo "PROXY_IMAGE=$(docker image inspect --format '{{index .RepoDigests 0}}' nginx:stable-alpine)"
} > images
install -d -m 0755 /opt/oet-qa
install -d -m 0750 -g 10001 /opt/oet-qa/control
install -d -m 0750 -g 10001 /opt/oet-qa/control/reports
key=/opt/oet-qa/control/worker.key
if [[ ! -s "$key" ]]; then
  openssl rand -hex 32 > "$key"
fi
chown root:10001 "$key"
chmod 0640 "$key"
install -d -m 0700 /var/lib/oetqa
if [[ ${4:-none} != none ]]; then
  python3 -B -c 'import sys, zen; zen.schedule(int(sys.argv[1]))' "$4"
fi
systemctl stop oet-qa.service 2>/dev/null || true
openssl genpkey -quiet -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out /opt/oet-qa/zen.pem
chmod 0600 /opt/oet-qa/zen.pem
openssl pkey -in /opt/oet-qa/zen.pem -pubout -out /opt/oet-qa/control/zen.pub
chown root:10001 /opt/oet-qa/control/zen.pub
chmod 0640 /opt/oet-qa/control/zen.pub
install -m 0644 worker.py zen.py compose.yml nginx.conf images /opt/oet-qa/
install -m 0640 -g 10001 zen-history.json /opt/oet-qa/control/zen-history.json
install -m 0644 oet-qa.service oetqa.slice /etc/systemd/system/
systemctl daemon-reload
since=$(date +%s)
systemctl enable --now oet-qa.service
systemctl is-active oet-qa.service
python3 -B -c 'from worker import idle_cores; print("Host idle CPUs after steal", round(idle_cores(), 2))'
systemctl show oetqa.slice -p MemoryMax -p MemorySwapMax -p CPUQuotaPerSecUSec
awk '/^Mem(Total|Available):/ {print $1, int($2/1024), "MiB"}' /proc/meminfo
for _ in {1..18}; do
  sleep 2
  state=$(journalctl --since "@$since" -u oet-qa.service -o cat --no-pager \
    | grep -E '^QA (connected|worker unavailable): [A-Za-z0-9 ]+$' | tail -1 || true)
  if [[ "$state" == "QA connected: "* && "$state" != "QA connected: Checking resources" ]]; then break; fi
done
echo "${state:-Waiting for the first worker heartbeat}"
systemctl is-enabled oet-qa.service
if [[ ${4:-none} != none ]]; then
  journalctl --since "@$since" -u oet-qa.service -o cat --no-pager | grep '^Zen VPS retest ' | tail -1
fi
systemctl is-active oet-qa.service
if [[ -s /var/lib/oetqa/zen-retest.json ]]; then
  python3 -B -c 'import json; r=json.load(open("/opt/oet-qa/control/reports/zen-report.json")); print("Zen dashboard pairs",len(r["pairs"]),"rounds",len(r["rounds"]))'
fi
rm -f worker.py zen.py zen-history.json compose.yml nginx.conf images deploy.sh oet-qa.service oetqa.slice
if [[ ${3:-skip} == verify || ${3:-skip} == probe ]]; then
  printf '%s\n' "$3" > /run/oetqa/verify-zen
  for _ in {1..490}; do
    [[ -e /run/oetqa/verify-zen ]] || break
    sleep 5
  done
  cat /run/oetqa/zen-results
  grep -q '^DONE' /run/oetqa/zen-results
  ! grep -q ' FAIL ' /run/oetqa/zen-results || exit 1
fi
