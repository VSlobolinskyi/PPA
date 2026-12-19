#!/usr/bin/env bash
# The smoke test of the live URL, run by deploy.yml after a deployment and by db-move.yml after a switch. App Service
# swaps or restarts the container after a change, and the old one may answer meanwhile (a free plan's cold start can
# take minutes), so it waits up to ten minutes until /health answers 200, naming EXPECT_COMMIT when that is set (the
# commit the new image was built with). Then a path that does not exist answers 404 as a problem document, and
# /t/tenant-a/customers answers 200 with a JSON array. Then it walks the seeded chain from the first customer: its
# invoices of the billing month answer 200 with two, one superseded and one issued that corrects it; the issued
# invoice answers 200 with its lines; the run it names answers 200. db-move.yml's switch runs the same walk, on a moved
# database that holds the chain. Any other answer fails with a line naming the path and the status, never a body.
#
# Data requests: 4 (customers, the month's invoices, the invoice, the run), none sent again. SPEC.md's rule R5 limits
# one client address to 30 data requests in 60 seconds, and its count for this script is at most 6.
#
# From the environment: HOST, the web app's host name; SMOKE_BASE, optional, the base URL in place of https://$HOST
# (the script's test points it at a local stub); SMOKE_MONTH, optional, the billing month the seed writes, 2026-11 if
# unset; EXPECT_COMMIT, optional; SMOKE_DATABASE, optional, the database the app now uses, named in the customers' line
# and the last line; GITHUB_SHA and RUNNER_TEMP, as GitHub sets them.
set -eo pipefail
base="${SMOKE_BASE:-https://$HOST}"
month="${SMOKE_MONTH:-2026-11}"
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

# get <path> <file>: one GET of the path into the file; any status but 200 fails, naming the path and the status.
get() {
  local status
  status="$(curl -s -o "$2" -w '%{http_code}' --max-time 120 "$base$1" || true)"
  if [ "$status" != "200" ]; then
    echo "::error::$1 answered $status, not 200."
    exit 1
  fi
}

# jq on Windows may end its -r output with a carriage return, so each id read below has it stripped.
customer="$(jq -r '.[0].id // empty' "$body" | tr -d '\r')"
if [ -z "$customer" ]; then
  echo "::error::/t/tenant-a/customers answered 200 with no customer to walk the chain from."
  exit 1
fi

path="/t/tenant-a/customers/$customer/invoices?month=$month"
list="$RUNNER_TEMP/invoices.json"
get "$path" "$list"
if ! jq -e 'type == "array" and length == 2' "$list" > /dev/null 2>&1; then
  echo "::error::$path answered 200, not with two invoices."
  exit 1
fi
superseded="$(jq -r '[.[] | select(.status == "superseded")] | if length == 1 then .[0].id else empty end' "$list" \
  2> /dev/null | tr -d '\r' || true)"
issued="$(jq -r --arg s "$superseded" '[.[] | select(.correctsInvoiceId == $s)] | if length == 1 then .[0].id else empty end' \
  "$list" 2> /dev/null | tr -d '\r' || true)"
if [ -z "$superseded" ] || [ -z "$issued" ]; then
  echo "::error::$path answered 200, not with a superseded invoice and one that corrects it."
  exit 1
fi
if ! jq -e --arg i "$issued" '[.[] | select(.id == $i)][0].status == "issued"' "$list" > /dev/null 2>&1; then
  echo "::error::$path answered 200, but the invoice that corrects $superseded is not issued."
  exit 1
fi

path="/t/tenant-a/invoices/$issued"
invoice="$RUNNER_TEMP/invoice.json"
get "$path" "$invoice"
run="$(jq -r --arg i "$issued" \
  'if .id == $i and (.lines | type == "array" and length > 0) then .settlementRunId // empty else empty end' \
  "$invoice" 2> /dev/null | tr -d '\r' || true)"
if [ -z "$run" ]; then
  echo "::error::$path answered 200, not with the invoice, its lines and its run."
  exit 1
fi

path="/t/tenant-a/runs/$run"
get "$path" "$RUNNER_TEMP/run.json"
if ! jq -e --arg r "$run" '.id == $r' "$RUNNER_TEMP/run.json" > /dev/null 2>&1; then
  echo "::error::$path answered 200, not with the run."
  exit 1
fi

walked="the chain of $month walked: invoice $superseded superseded by issued invoice $issued, its run $run"
if [ -n "${SMOKE_DATABASE:-}" ]; then
  echo "smoke: $walked, the app on database $SMOKE_DATABASE"
else
  echo "$walked."
fi
