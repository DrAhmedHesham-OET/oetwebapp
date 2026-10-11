# VPS host scripts

Root scripts that run on the production VPS from `/etc/cron.d`. They are not built into any image, and the deploy pipeline does not install or update them. Each file here is byte-identical to the copy that runs on the host.

| Script | Host path | Cron file | Schedule |
| --- | --- | --- | --- |
| `oet-watchdog.sh` | `/usr/local/bin/oet-watchdog.sh` | `oet-watchdog` | every 2 min |
| `oet-idle-slot.sh` | `/usr/local/bin/oet-idle-slot.sh` | `oet-idle-slot` | every 10 min |
| `oet-image-retention.sh` | `/usr/local/sbin/oet-image-retention.sh` | `oet-image-retention` | daily 04:15 |
| `oet-backup-rotate.sh` | `/usr/local/bin/oet-backup-rotate.sh` | `oet-backup-rotate` | daily 03:35 |

- `oet-watchdog.sh` acts outside the pipeline. It recreates the OET `web` and `learner-api` containers when a router slot is unhealthy, and it also heals other projects on the same host (the nginx-proxy-manager and landing containers).
- `oet-idle-slot.sh` stops the idle blue/green colour about 2 hours after a deploy. `oet-watchdog.sh` depends on this, because it starts a stopped colour when the live one fails.
- `oet-backup-rotate.sh` keeps the newest 7 database dumps and 2 media archives in the local backup folder. The older 05:30 prune job (`oet-backup-retention`, keep 3) was removed on 12 Oct 2026.
