#!/usr/bin/env bash
# The smoke test of the page, run by deploy.yml after the page's upload, once the API's own smoke test has passed. It
# prints the page's URL first, so the deploy's log names it. A page just uploaded may not answer at once, so it asks for
# the page's / until it answers 200: at most 15 tries, each cut off after 10 seconds, 10 seconds apart, so the wait
# ends within 290 seconds, under five minutes, however the page answers. Then:
# - / is built for this API origin: its Content-Security-Policy meta tag names the API's origin, https://$API_HOST, in
#   connect-src, the origin deploy.yml builds the page with, so a page built for another origin fails (an earlier
#   upload built for the same origin passes: the check cannot tell it from this run's);
# - / carries X-Robots-Tag: noindex and the page's noindex meta tag;
# - /robots.txt disallows everything;
# - a deep link, /t/tenant-a/customers, answers 200 with the same HTML as /, which the configuration's fallback serves;
# - the API's /t/tenant-a/customers, asked with the page's origin, answers 200 with Access-Control-Allow-Origin equal to
#   it and Retry-After among Access-Control-Expose-Headers;
# - the same route, asked with another origin, answers 200 with no Access-Control-Allow-Origin.
# The API's database may be waking up: a 503 is waited out once, for its Retry-After, then the request is sent again.
# Any other answer fails with a line naming the check. Of the answers it prints the statuses, the page's X-Robots-Tag,
# the API's CORS headers and, of the page's HTML, only the connect-src directive of its Content-Security-Policy; no
# other part of a body.
#
# Data requests to the API: 2, or 4 if both answer 503 at first. SPEC.md's rule R5 limits one client address to 30
# data requests in 60 seconds. The page's requests are not the API's.
#
# From the environment: PAGE_HOST, the Static Web App's host name; API_HOST, the web app's host name; PAGE_BASE and
# API_BASE, optional, the base URLs in place of https://$PAGE_HOST and https://$API_HOST (the script's test points them
# at local stubs; the Origin sent is always https://$PAGE_HOST, and the origin the page must name https://$API_HOST);
# PAGE_WAIT_TRIES and PAGE_WAIT_SECONDS, optional, the wait for /, 15 tries 10 seconds apart if unset; RUNNER_TEMP, as
# GitHub sets it.
set -eo pipefail
page_origin="https://$PAGE_HOST"
page_base="${PAGE_BASE:-$page_origin}"
api_origin="https://$API_HOST"
api_base="${API_BASE:-$api_origin}"
other_origin="https://example.invalid"
tries="${PAGE_WAIT_TRIES:-15}"
pause="${PAGE_WAIT_SECONDS:-10}"
# Each try for / is cut off after this many seconds; every other request after 120, since the API may be waking.
try_seconds=10
dir="$RUNNER_TEMP/page-smoke"
mkdir -p "$dir"

echo "The page is at $page_origin"

# fetch <url> <name> [origin] [seconds]: one GET into $dir/<name>.body and $dir/<name>.headers, cut off after the
# seconds (120 if unset); prints the status.
fetch() {
  local origin=()
  if [ -n "${3:-}" ]; then
    origin=(-H "Origin: $3")
  fi
  curl -s -o "$dir/$2.body" -D "$dir/$2.headers" -w '%{http_code}' --max-time "${4:-120}" "${origin[@]}" "$1" || true
}

# header <name> <header>: the header's last value in $dir/<name>.headers, trimmed; empty when absent.
header() {
  grep -i "^$2:" "$dir/$1.headers" 2> /dev/null | tail -n 1 | cut -d: -f2- | tr -d '\r' | sed 's/^ *//; s/ *$//' || true
}

for attempt in $(seq 1 "$tries"); do
  status="$(fetch "$page_base/" index "" "$try_seconds")"
  if [ "$status" = "200" ]; then
    echo "The page's / answered 200 (attempt $attempt)."
    break
  fi
  if [ "$attempt" -eq "$tries" ]; then
    echo "::error::The page's / did not answer 200 in $tries tries, each cut off after $try_seconds seconds and" \
      "$pause seconds apart, at most $((tries * try_seconds + (tries - 1) * pause)) seconds (last status $status)."
    exit 1
  fi
  sleep "$pause"
done

# The built page's policy, from its meta tag: the build writes the attribute's quotes as &#39;, which are decoded here.
policy="$(grep -io '<meta http-equiv="Content-Security-Policy" content="[^"]*"' "$dir/index.body" | head -n 1 |
  sed 's/^.*content="//; s/"$//; s/&#39;/'"'"'/g; s/&#x27;/'"'"'/g; s/&amp;/\&/g' || true)"
connect="$(tr ';' '\n' <<< "$policy" | sed 's/^ *//; s/ *$//' | grep -i '^connect-src ' | head -n 1 || true)"
if [[ " $connect " != *" $api_origin "* ]]; then
  echo "::error::The page's / is not built for this API origin: its Content-Security-Policy's connect-src" \
    "does not name $api_origin (it reads '${connect:-none}')."
  exit 1
fi
echo "The page's / is built for $api_origin: $connect."

robots_header="$(header index X-Robots-Tag)"
if [[ "${robots_header,,}" != *noindex* ]]; then
  echo "::error::The page's / answered without X-Robots-Tag: noindex (it sent '${robots_header:-none}')."
  exit 1
fi
if ! grep -qi '<meta name="robots" content="noindex"' "$dir/index.body"; then
  echo "::error::The page's / answered without its noindex meta tag."
  exit 1
fi
echo "The page's / carries X-Robots-Tag: $robots_header and the noindex meta tag."

status="$(fetch "$page_base/robots.txt" robots)"
if [ "$status" != "200" ] || ! tr -d '\r' < "$dir/robots.body" | grep -qx 'Disallow: /'; then
  echo "::error::The page's /robots.txt answered $status, not 200 with Disallow: /."
  exit 1
fi
echo "The page's /robots.txt answered 200 with Disallow: /."

status="$(fetch "$page_base/t/tenant-a/customers" deep)"
if [ "$status" != "200" ] || ! cmp -s "$dir/index.body" "$dir/deep.body"; then
  echo "::error::The page's /t/tenant-a/customers answered $status, not 200 with the page's HTML."
  exit 1
fi
echo "The page's /t/tenant-a/customers answered 200 with the page's HTML."

# api <name> <origin>: the API's /t/tenant-a/customers asked with the origin; a 503 is waited out once, for its
# Retry-After (30 seconds when it sends none a number, at most 300), and sent again. Prints the last status.
api() {
  local status delay
  status="$(fetch "$api_base/t/tenant-a/customers" "$1" "$2")"
  if [ "$status" = "503" ]; then
    delay="$(header "$1" Retry-After)"
    if ! [[ "$delay" =~ ^[0-9]+$ ]]; then
      delay=30
    elif [ "$delay" -gt 300 ]; then
      delay=300
    fi
    echo "The API answered 503 to the request with Origin $2, waking its database: sent again in $delay seconds." >&2
    sleep "$delay"
    status="$(fetch "$api_base/t/tenant-a/customers" "$1" "$2")"
  fi
  echo "$status"
}

status="$(api cors-page "$page_origin")"
allowed="$(header cors-page Access-Control-Allow-Origin)"
exposed="$(header cors-page Access-Control-Expose-Headers)"
if [ "$status" != "200" ]; then
  echo "::error::The API's /t/tenant-a/customers with Origin $page_origin answered $status, not 200."
  exit 1
fi
if [ "$allowed" != "$page_origin" ]; then
  echo "::error::The API answered Origin $page_origin with Access-Control-Allow-Origin '${allowed:-none}', not the page's origin."
  exit 1
fi
if ! tr ',' '\n' <<< "$exposed" | sed 's/^ *//; s/ *$//' | grep -qix 'Retry-After'; then
  echo "::error::The API answered Origin $page_origin with Access-Control-Expose-Headers '${exposed:-none}', without Retry-After."
  exit 1
fi
echo "The API answered Origin $page_origin with 200, Access-Control-Allow-Origin $allowed and Retry-After exposed."

status="$(api cors-other "$other_origin")"
allowed="$(header cors-other Access-Control-Allow-Origin)"
if [ "$status" != "200" ]; then
  echo "::error::The API's /t/tenant-a/customers with Origin $other_origin answered $status, not 200."
  exit 1
fi
if [ -n "$allowed" ]; then
  echo "::error::The API answered Origin $other_origin with Access-Control-Allow-Origin '$allowed': it allows only the page's origin."
  exit 1
fi
echo "The API answered Origin $other_origin with 200 and no Access-Control-Allow-Origin."
echo "The page's smoke test passed."
