#!/usr/bin/env bash
set -euo pipefail

SBOM_PATH="${SBOM_OUTPUT:-sbom-sca-artifacts/sbom.json}"
OUTPUT_PATH="${SCA_OUTPUT:-sbom-sca-artifacts/sca.json}"
FAIL_ON="${SCA_FAIL_ON:-high}"
GRYPE_IMAGE="${GRYPE_IMAGE:-anchore/grype:v0.85.0}"

if [ ! -s "$SBOM_PATH" ]; then
  echo "SBOM file not found: $SBOM_PATH" >&2
  exit 1
fi

mkdir -p "$(dirname "$OUTPUT_PATH")"

status=0
if command -v grype >/dev/null 2>&1; then
  grype "sbom:$SBOM_PATH" -o json --fail-on "$FAIL_ON" > "$OUTPUT_PATH" || status=$?
else
  docker run --rm -v "$PWD:/workspace:ro" "$GRYPE_IMAGE" "sbom:/workspace/$SBOM_PATH" -o json --fail-on "$FAIL_ON" > "$OUTPUT_PATH" || status=$?
fi

echo "SCA report written to $OUTPUT_PATH"

# A green run means nothing unless the log shows what was actually catalogued.
if command -v jq >/dev/null 2>&1; then
  echo "Packages catalogued by type:"
  jq -r '[.artifacts[].type] | group_by(.) | map("  \(.[0]): \(length)") | .[]' "$SBOM_PATH"
  echo "Matches by severity:"
  jq -r '[.matches[].vulnerability.severity] | group_by(.) | map("  \(.[0]): \(length)") | .[]' "$OUTPUT_PATH"
fi

exit "$status"
