#!/usr/bin/env bash
# oet-watchdog — keeps oetwithdrhesham.co.uk + app/api reachable. Runs from cron every 2 min.
# Heals four known failure modes:
#  1. nginx-proxy-manager crash-loop caused by a proxy host whose upstream container is gone
#     (auto-disables ONLY the broken host in NPM's DB + conf, then restarts NPM).
#  2. OET blue/green router slot desync (routers point at a colour that is not running/healthy).
#  3. Live OET slot dead while the other colour is STOPPED (idle slot stopped by
#     oet-idle-slot.sh): starts the stopped colour, waits for healthy, flips routers.
#     Only after 2 consecutive unhealthy probes, never while a deploy is running.
#  4. oetwebsite landing container missing/stopped.
# 2026-09-27: colour now derived from the routers' ACTIVE_SLOT and container health
# (previously "whichever colour exists", which chose blue whenever both slots ran).
set -u
LOG=/var/log/oet-watchdog.log
NPM=nginx-proxy-manager-app-1
NPM_DATA=/opt/docker/nginx-proxy-manager/data
LOCK=/run/oet-watchdog.lock
UNHEALTHY_COUNT=/run/oet-watchdog.unhealthy
exec 9>"$LOCK"; flock -n 9 || exit 0
log(){ echo "$(date -Is) $*" >>"$LOG"; }

ok(){ curl -sk -o /dev/null -m 10 -w '%{http_code}' --resolve "$1:443:127.0.0.1" "https://$1$2"; }

site=$(ok oetwithdrhesham.co.uk /)
app=$(ok app.oetwithdrhesham.co.uk /)
api=$(ok api.oetwithdrhesham.co.uk /health/ready)
case "$site$app$api" in
  *000*|*502*|*503*) ;;
  *) rm -f "$UNHEALTHY_COUNT"; exit 0 ;;  # all healthy
esac

# Never fight a running deploy (it recreates routers/slots itself).
if pgrep -f 'auto-deploy-ghcr|rollout-release|deploy-direct|deploy-prod' >/dev/null 2>&1; then
  log "UNHEALTHY site=$site app=$app api=$api — deploy in progress, skipping recovery"
  exit 0
fi
n=$(( $(cat "$UNHEALTHY_COUNT" 2>/dev/null || echo 0) + 1 )); echo "$n" >"$UNHEALTHY_COUNT"
log "UNHEALTHY site=$site app=$app api=$api (consecutive=$n) — starting recovery"

# --- 1. NPM crash-loop: disable proxy hosts with dead upstreams (max 10 rounds) ---
for i in $(seq 1 10); do
  if docker exec "$NPM" nginx -t >/tmp/oet-nginxt 2>&1; then break; fi
  err=$(docker logs "$NPM" --tail 5 2>&1; cat /tmp/oet-nginxt)
  conf=$(echo "$err" | grep -oP 'proxy_host/\K[0-9]+(?=\.conf)' | head -1)
  if [ -n "${conf:-}" ]; then
    log "disabling broken NPM proxy_host $conf: $(echo "$err" | grep -m1 emerg)"
    sqlite3 "$NPM_DATA/database.sqlite" "UPDATE proxy_host SET enabled=0 WHERE id=$conf;" 2>>"$LOG"
    mv -f "$NPM_DATA/nginx/proxy_host/$conf.conf" "$NPM_DATA/nginx/proxy_host/$conf.conf.disabled" 2>>"$LOG"
    docker restart "$NPM" >>"$LOG" 2>&1; sleep 12
  else
    docker restart "$NPM" >>"$LOG" 2>&1; sleep 12; break
  fi
done

# --- 2/3. OET slot selection from routers + health ---
running(){ docker ps --format '{{.Names}}' | grep -qx "$1"; }
healthy(){ [ "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$1" 2>/dev/null)" = healthy ]; }
slot_ok(){ running "oet-web-$1" && running "oet-api-$1" && healthy "oet-web-$1" && healthy "oet-api-$1"; }
other(){ case "$1" in blue) echo green;; green) echo blue;; esac; }
start_slot(){  # start stopped containers of colour $1 and wait up to 2 min for healthy
  local c
  for c in "oet-api-$1" "oet-web-$1"; do
    running "$c" || { log "starting stopped $c"; docker start "$c" >>"$LOG" 2>&1; }
  done
  for _ in $(seq 1 12); do sleep 10; slot_ok "$1" && return 0; done
  return 1
}
router_slot=$(docker inspect oet-web --format '{{range .Config.Env}}{{println .}}{{end}}' 2>/dev/null | awk -F= '$1=="ACTIVE_SLOT"{print $2}')
color=""
if [ -n "$router_slot" ] && slot_ok "$router_slot"; then
  color=$router_slot
elif [ -n "$router_slot" ] && slot_ok "$(other "$router_slot")"; then
  color=$(other "$router_slot")
  log "live slot $router_slot unhealthy, $color is healthy"
elif [ "$n" -ge 2 ] && [ -n "$router_slot" ]; then
  # Neither colour healthy for 2 probes: start whatever is stopped, live colour first.
  if start_slot "$router_slot"; then color=$router_slot
  elif start_slot "$(other "$router_slot")"; then color=$(other "$router_slot")
  else log "no OET slot could be brought healthy"; fi
else
  log "no healthy OET slot yet (consecutive=$n); waiting for next probe before starting containers"
fi

if [ -n "$color" ] && [ "$router_slot" != "$color" ]; then
  log "slot desync: routers=$router_slot healthy=$color — flipping routers to $color"
  sed -i "s/^ACTIVE_SLOT=.*/ACTIVE_SLOT=$color/" /opt/oetwebapp/.deploy/active-slot.env
  (cd /opt/oetwebapp && ACTIVE_SLOT=$color docker compose --env-file .env.production -p oetwebsite \
     -f docker-compose.production.yml up -d --no-deps --force-recreate web learner-api) >>"$LOG" 2>&1
fi
if ! running oet-web || ! running oet-api; then
  log "OET routers down — restarting"
  (cd /opt/oetwebapp && ACTIVE_SLOT=${color:-$(awk -F= '$1=="ACTIVE_SLOT"{print $2}' /opt/oetwebapp/.deploy/active-slot.env)} \
     docker compose --env-file .env.production -p oetwebsite -f docker-compose.production.yml up -d --no-deps web learner-api) >>"$LOG" 2>&1
fi

# --- 4. Landing site container ---
if ! running oetwebsite; then
  log "oetwebsite landing container down — starting"
  (cd /opt/docker/oetwebsite-stack && docker compose up -d) >>"$LOG" 2>&1
fi

sleep 8
log "post-recovery site=$(ok oetwithdrhesham.co.uk /) app=$(ok app.oetwithdrhesham.co.uk /) api=$(ok api.oetwithdrhesham.co.uk /health/ready)"
