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
key=/opt/oet-qa/control/worker.key
if [[ ! -s "$key" ]]; then
  openssl rand -hex 32 > "$key"
fi
chown root:10001 "$key"
chmod 0640 "$key"
systemctl stop oet-qa.service 2>/dev/null || true
install -m 0644 worker.py compose.yml nginx.conf images /opt/oet-qa/
install -m 0644 oet-qa.service oetqa.slice /etc/systemd/system/
systemctl daemon-reload
systemctl enable --now oet-qa.service
systemctl is-active oet-qa.service
systemctl show oetqa.slice -p MemoryMax -p MemorySwapMax -p CPUQuotaPerSecUSec
awk '/^Mem(Total|Available):/ {print $1, int($2/1024), "MiB"}' /proc/meminfo
rm -f worker.py compose.yml nginx.conf images deploy.sh oet-qa.service oetqa.slice
