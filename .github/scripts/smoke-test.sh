#!/usr/bin/env bash
# The smoke test of the live URL, run by deploy.yml after a deployment and by db-move.yml after a switch. App Service
# swaps or restarts the container after a change, and the old one may answer meanwhile (a free plan's cold start can
# take minutes), so it waits up to ten minutes until /health answers 200, naming EXPECT_COMMIT when that is set (the
# commit the new image was built with). Then a path that does not exist answers 404 as a problem document, and a data
# route answers 200 with a JSON array. Any other answer fails.
#
# From the environment: HOST, the web app's host name; EXPECT_COMMIT, optional; SMOKE_DATABASE, optional, the database
# the app now uses, named in the last line; GITHUB_SHA and RUNNER_TEMP, as GitHub sets them.
set -eo pipefail
base="https://$HOST"
health="$RUNNER_TEMP/health.json"
for attempt in $(seq 1 60); do
  status="$(curl -s -o "$health" -w '%{http_code}' --max-time 30 "$base/health" || true)"
  if [ -n "${EXPECT_COMMIT:-}" ]; then
    commit="$(jq -r '.commit // empty' "$health" 2> /dev/null || true)"
    if [ "$status" = "200" ] && [ "$commit" = "$EXPECT_COMMIT" ]; then
      echo "/health answered 200 from the new image, commit $commit (attempt $attempt)."
      break
    fi
    if [ "$attempt" -eq 60 ]; then
      echo "::error::/health did not answer 200 with commit $EXPECT_COMMIT within ten minutes (last status $status, commit ${commit:-none})."
      exit 1
    fi
  else
    if [ "$status" = "200" ]; then
      echo "/health answered 200 (attempt $attempt)."
      break
    fi
    if [ "$attempt" -eq 60 ]; then
      echo "::error::/health did not answer 200 within ten minutes (last status $status)."
      exit 1
    fi
  fi
  sleep 10
done

headers="$RUNNER_TEMP/missing.headers"
status="$(curl -s -o /dev/null -D "$headers" -w '%{http_code}' --max-time 60 "$base/no-such-path-$GITHUB_SHA")"
type="$(grep -i '^content-type:' "$headers" | tail -n 1 | cut -d: -f2- | tr -d ' \r')"
if [ "$status" != "404" ] || [[ "$type" != application/problem+json* ]]; then
  echo "::error::A missing path answered $status with $type, not 404 with application/problem+json."
  exit 1
fi
echo "A missing path answered 404 with $type."

body="$RUNNER_TEMP/customers.json"
status="$(curl -s -o "$body" -w '%{http_code}' --max-time 120 "$base/t/tenant-a/customers")"
if [ "$status" != "200" ] || ! jq -e 'type == "array"' "$body" > /dev/null; then
  echo "::error::/t/tenant-a/customers answered $status, not 200 with a JSON array."
  exit 1
fi
if [ -n "${SMOKE_DATABASE:-}" ]; then
  echo "smoke: /t/tenant-a/customers answered 200 with $(jq length "$body") customer(s), the app on database $SMOKE_DATABASE"
else
  echo "/t/tenant-a/customers answered 200 with $(jq length "$body") customer(s)."
fi
