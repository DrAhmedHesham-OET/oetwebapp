#!/usr/bin/env bash
# oet-idle-slot.sh — stops the idle OET blue/green slot 2 h after a deploy (saves ~0.9 GB RAM).
# Cron: /etc/cron.d/oet-idle-slot (every 10 min). Added 2026-09-27.
#
# It only ever `docker stop`s (never removes) the idle colour, by container ID resolved at
# inspection time, so a slot recreated by a deploy in the meantime is untouched and the stopped
# slot keeps its image referenced. The CI deploy (auto-deploy-ghcr.sh) recreates the inactive
# slot with `up -d`, which starts it again automatically.
#
# Rollback after the idle slot was stopped (the old release):
#   docker start oet-api-<old> oet-web-<old>        # wait until both are healthy, then
#   cd /opt/oetwebapp && ACTIVE_SLOT=<old> docker compose --env-file .env.production \
#      -p oetwebsite -f docker-compose.production.yml up -d --no-deps --force-recreate web learner-api
#   (oet-watchdog.sh does the start+flip automatically if the live slot dies.)
#
# Guards: routers must agree on ACTIVE_SLOT; no deploy process running; live slot healthy and
# public probes OK; routers, idle containers and the last recorded deploy all older than 2 h;
# idle containers older than the routers.
# Usage: oet-idle-slot.sh [--dry-run] [--verbose]
set -uo pipefail
LOG=/var/log/oet-idle-slot.log; LOCK=/run/oet-idle-slot.lock; APP=/opt/oetwebapp; IDLE_AFTER=7200
DRY=false; VERB=false
for a in "$@"; do case "$a" in --dry-run) DRY=true; VERB=true;; --verbose) VERB=true;; esac; done
exec 9>"$LOCK"; flock -n 9 || exit 0
log(){ echo "$(date -Is) $*" >>"$LOG"; $VERB && echo "$*"; }
say(){ $VERB && echo "$*"; return 0; }
env_slot(){ docker inspect "$1" -f '{{range .Config.Env}}{{println .}}{{end}}' 2>/dev/null | awk -F= '$1=="ACTIVE_SLOT"{print $2}'; }
started(){ local t; t=$(docker inspect -f '{{.State.StartedAt}}' "$1" 2>/dev/null) && date -d "$t" +%s 2>/dev/null || echo 0; }
healthy(){ [ "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$1" 2>/dev/null)" = healthy ]; }
running(){ [ "$(docker inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]; }
probe(){ curl -sk -o /dev/null -m 10 -w '%{http_code}' --resolve "$1:443:127.0.0.1" "https://$1$2"; }
other(){ case "$1" in blue) echo green;; green) echo blue;; esac; }

if pgrep -f 'auto-deploy-ghcr|rollout-release|deploy-direct|deploy-prod|docker-compose.production.yml' >/dev/null; then
  say "deploy in progress; nothing done"; exit 0; fi
w=$(env_slot oet-web); a=$(env_slot oet-api)
if [ -z "$w" ] || [ "$w" != "$a" ]; then log "routers disagree or unset (web=$w api=$a); nothing done"; exit 0; fi
live=$w; idle=$(other "$live")

f=$APP/.deploy/active-slot.env
if [ "$(awk -F= '$1=="ACTIVE_SLOT"{print $2}' "$f" 2>/dev/null)" != "$live" ]; then
  $DRY || echo "ACTIVE_SLOT=$live" > "$f"; log "active-slot.env corrected to $live (routers)"; fi

if ! healthy "oet-web-$live" || ! healthy "oet-api-$live"; then say "live slot $live not healthy; nothing done"; exit 0; fi
pa=$(probe app.oetwithdrhesham.co.uk /api/health); pi=$(probe api.oetwithdrhesham.co.uk /health/ready)
if [ "$pa" != 200 ] || [ "$pi" != 200 ]; then log "public probes app=$pa api=$pi; not stopping $idle"; exit 0; fi
if ! running "oet-web-$idle" && ! running "oet-api-$idle"; then say "idle slot $idle already stopped"; exit 0; fi

now=$(date +%s); rw=$(started oet-web); ra=$(started oet-api); rmax=$(( rw > ra ? rw : ra ))
iw=$(started "oet-web-$idle"); ia=$(started "oet-api-$idle"); imax=$(( iw > ia ? iw : ia ))
last=$(tail -n1 "$APP/.deploy/auto-deploy-history.tsv" 2>/dev/null | cut -f1)
lt=$(date -d "${last:-1970-01-01}" +%s 2>/dev/null || echo 0)
if [ $((now-rmax)) -lt $IDLE_AFTER ] || [ $((now-imax)) -lt $IDLE_AFTER ] || [ $((now-lt)) -lt $IDLE_AFTER ] || [ "$imax" -gt "$rmax" ]; then
  say "not yet: routers up $(( (now-rmax)/60 ))m, idle $idle up $(( (now-imax)/60 ))m, last deploy $(( (now-lt)/60 ))m ago"; exit 0; fi

ids=$(docker inspect -f '{{.Id}}' "oet-web-$idle" "oet-api-$idle" 2>/dev/null | tr '\n' ' ')
log "stopping idle slot $idle (live=$live, routers up $(( (now-rmax)/60 ))m): $(echo "$ids" | cut -c1-12)…"
if $DRY; then echo "DRY: docker stop -t 30 $ids"; exit 0; fi
# shellcheck disable=SC2086
docker stop -t 30 $ids >>"$LOG" 2>&1
log "done: app=$(probe app.oetwithdrhesham.co.uk /api/health) api=$(probe api.oetwithdrhesham.co.uk /health/ready)"
