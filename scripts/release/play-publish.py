#!/usr/bin/env python3
"""Google Play publisher that runs on GitHub Actions.

Replaces the local `automation/` toolkit (lost with the owner's Windows reinstall,
2026-10-19). Nothing is installed on the owner's PC: `mobile-release.yml` and
`release-all.yml` call this script on a hosted runner.

Commands
  max-code                  highest versionCode on any Play track or uploaded bundle
  list-tracks               print every track and its releases
  cut --aab F --version V --version-code N [--notes TEXT]
                            upload F once and point EVERY track that already has a live
                            release at it, in one atomic edit (the "cut all app releases"
                            rule: never leave a live track such as alpha or production
                            behind). Idempotent: a rerun for a code that is already live
                            on every live track changes nothing.

Credentials: env PLAY_SERVICE_ACCOUNT_JSON (the service-account key JSON, a repository
secret). The account must be invited under Play Console > Users and permissions with
release access to the app. The key is never printed or written to disk.
"""
import argparse
import json
import os
import sys

PACKAGE = "com.oetwithdrhesham.app"
LIVE_STATUSES = {"completed", "inProgress"}
DEFAULT_NOTES = "Performance and reliability improvements."


def die(message):
    print(f"::error::{message}", file=sys.stderr)
    sys.exit(1)


def build_service():
    raw = os.environ.get("PLAY_SERVICE_ACCOUNT_JSON", "").strip()
    if not raw:
        die(
            "PLAY_SERVICE_ACCOUNT_JSON repository secret is not set. Create a service-account key "
            "in Google Cloud (project serious-arcana-507317-n8), make sure the account is invited "
            "in Play Console > Users and permissions, then add the key JSON as that secret."
        )
    try:
        info = json.loads(raw)
    except json.JSONDecodeError:
        die("PLAY_SERVICE_ACCOUNT_JSON is not valid JSON.")
    from google.oauth2 import service_account
    from googleapiclient.discovery import build

    credentials = service_account.Credentials.from_service_account_info(
        info, scopes=["https://www.googleapis.com/auth/androidpublisher"]
    )
    return build("androidpublisher", "v3", credentials=credentials, cache_discovery=False)


def open_edit(service):
    return service.edits().insert(packageName=PACKAGE, body={}).execute()["id"]


def discard_edit(service, edit_id):
    try:
        service.edits().delete(packageName=PACKAGE, editId=edit_id).execute()
    except Exception:  # an already-committed or expired edit is not an error here
        pass


def read_tracks(service, edit_id):
    return service.edits().tracks().list(packageName=PACKAGE, editId=edit_id).execute().get("tracks", [])


def release_codes(release):
    return {int(code) for code in release.get("versionCodes", [])}


def live_track_names(tracks):
    return [
        track["track"]
        for track in tracks
        if any(release.get("status") in LIVE_STATUSES for release in track.get("releases", []))
    ]


def bundle_codes(service, edit_id):
    response = service.edits().bundles().list(packageName=PACKAGE, editId=edit_id).execute()
    return {int(bundle["versionCode"]) for bundle in response.get("bundles", [])}


def all_codes(service, edit_id, tracks):
    codes = bundle_codes(service, edit_id)
    for track in tracks:
        for release in track.get("releases", []):
            codes |= release_codes(release)
    return codes


def describe(tracks):
    lines = []
    for track in sorted(tracks, key=lambda t: t["track"]):
        for release in track.get("releases", []):
            codes = ",".join(str(code) for code in sorted(release_codes(release)))
            lines.append(f"{track['track']:<12} {release.get('status', '?'):<11} {release.get('name', ''):<12} codes=[{codes}]")
        if not track.get("releases"):
            lines.append(f"{track['track']:<12} (empty)")
    return "\n".join(lines)


def cmd_max_code(service, _args):
    edit_id = open_edit(service)
    try:
        codes = all_codes(service, edit_id, read_tracks(service, edit_id))
    finally:
        discard_edit(service, edit_id)
    print(max(codes) if codes else 0)


def cmd_list_tracks(service, _args):
    edit_id = open_edit(service)
    try:
        print(describe(read_tracks(service, edit_id)))
    finally:
        discard_edit(service, edit_id)


def commit(service, edit_id):
    from googleapiclient.errors import HttpError

    try:
        service.edits().commit(packageName=PACKAGE, editId=edit_id).execute()
    except HttpError as error:
        # Play refuses a commit while another change is awaiting review unless told not to send it.
        if b"changesNotSentForReview" not in (error.content or b""):
            raise
        service.edits().commit(packageName=PACKAGE, editId=edit_id, changesNotSentForReview=True).execute()


def cmd_cut(service, args):
    from googleapiclient.http import MediaFileUpload

    if not os.path.isfile(args.aab) or os.path.getsize(args.aab) == 0:
        die(f"AAB not found or empty: {args.aab}")
    code = int(args.version_code)
    edit_id = open_edit(service)
    committed = False
    try:
        tracks = read_tracks(service, edit_id)
        live = live_track_names(tracks)
        if not live:
            die("No Play track has a live release; refusing to guess where to publish.")

        behind = [
            name
            for name in live
            if not any(
                code in release_codes(release) and release.get("status") in LIVE_STATUSES
                for track in tracks
                if track["track"] == name
                for release in track.get("releases", [])
            )
        ]
        if not behind:
            print(f"versionCode {code} is already live on every live track ({', '.join(live)}); nothing to do.")
            return

        if code in bundle_codes(service, edit_id):
            print(f"versionCode {code} is already uploaded; assigning without re-upload.")
        else:
            print(f"Uploading {args.aab} ({os.path.getsize(args.aab)} bytes) as versionCode {code} ...")
            media = MediaFileUpload(args.aab, mimetype="application/octet-stream", resumable=True)
            uploaded = service.edits().bundles().upload(packageName=PACKAGE, editId=edit_id, media_body=media).execute()
            if int(uploaded["versionCode"]) != code:
                die(f"Uploaded bundle has versionCode {uploaded['versionCode']}, expected {code}. Build and input disagree.")

        notes = args.notes or DEFAULT_NOTES
        for name in live:
            service.edits().tracks().update(
                packageName=PACKAGE,
                editId=edit_id,
                track=name,
                body={
                    "track": name,
                    "releases": [
                        {
                            "name": args.version,
                            "versionCodes": [str(code)],
                            "status": "completed",
                            "releaseNotes": [{"language": "en-US", "text": notes}],
                        }
                    ],
                },
            ).execute()
            print(f"staged {args.version} ({code}) on track '{name}'")

        commit(service, edit_id)
        committed = True
    finally:
        if not committed:
            discard_edit(service, edit_id)

    # Prove it from a fresh read, not from our own request.
    verify_id = open_edit(service)
    try:
        after = read_tracks(service, verify_id)
    finally:
        discard_edit(service, verify_id)
    print(describe(after))
    missing = [
        name
        for name in live
        if not any(
            code in release_codes(release)
            for track in after
            if track["track"] == name
            for release in track.get("releases", [])
        )
    ]
    if missing:
        die(f"After commit these tracks do not carry versionCode {code}: {', '.join(missing)}")
    print(json.dumps({"tracks_synced": live, "version": args.version, "version_code": code}))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    sub.add_parser("max-code")
    sub.add_parser("list-tracks")
    cut = sub.add_parser("cut")
    cut.add_argument("--aab", required=True)
    cut.add_argument("--version", required=True)
    cut.add_argument("--version-code", required=True)
    cut.add_argument("--notes", default="")
    args = parser.parse_args()

    service = build_service()
    {"max-code": cmd_max_code, "list-tracks": cmd_list_tracks, "cut": cmd_cut}[args.command](service, args)


if __name__ == "__main__":
    main()
