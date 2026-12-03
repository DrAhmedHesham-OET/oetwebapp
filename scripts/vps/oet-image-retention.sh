#!/usr/bin/env bash
# Keep only the newest 4 blue/green rollback images per OET repo. Never deletes
# in-use images (docker rmi refuses those). Added 2026-07-17.
set -uo pipefail
for repo in ghcr.io/drahmedhesham-oet/oetwebapp-api ghcr.io/drahmedhesham-oet/oetwebapp-web \
            ghcr.io/jerryboganda/oetwebapp-api ghcr.io/jerryboganda/oetwebapp-web; do
  docker images "$repo" --format '{{.ID}} {{.CreatedAt}}'     | sort -k2 -r | awk 'NR>4{print $1}'     | while read -r id; do docker rmi "$id" >/dev/null 2>&1 || true; done
done
