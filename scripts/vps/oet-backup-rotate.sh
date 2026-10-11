#!/usr/bin/env bash
# rclone-powered retention for OET backups (host-side).
# Keeps: newest 7 DB dumps (~470MB) + newest 2 media archives (~9GB).
# Older files are deleted automatically after each nightly backup.
set -euo pipefail

BACKUPS=/var/lib/docker/volumes/oetwebsite_oet_db_backups/_data
KEEP_DUMPS=7
KEEP_MEDIA=2
REMOTE=":local:${BACKUPS}"

log() { echo "[$(date '+%Y-%m-%dT%H:%M:%S%z')] $*"; }

# Newest first (timestamped filenames sort chronologically)
mapfile -t dumps < <(rclone lsf "$REMOTE" --files-only --include 'oet-*.dump' 2>/dev/null | sort -r)
for ((i=KEEP_DUMPS; i<${#dumps[@]}; i++)); do
  log "prune dump ${dumps[$i]}"
  rclone deletefile ":local:${BACKUPS}/${dumps[$i]}"
done

mapfile -t media < <(rclone lsf "$REMOTE" --files-only --include 'oet-media-*.tar.gz' 2>/dev/null | sort -r)
for ((i=KEEP_MEDIA; i<${#media[@]}; i++)); do
  log "prune media ${media[$i]}"
  rclone deletefile ":local:${BACKUPS}/${media[$i]}"
done

log "done: ${#dumps[@]} dumps seen (kept $KEEP_DUMPS), ${#media[@]} media seen (kept $KEEP_MEDIA)"
