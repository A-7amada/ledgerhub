#!/usr/bin/env bash
# LH-090: scripted load run against a deployed LedgerHub.
# Usage: run.sh BASE_URL COMPANY USER PASS [REQUESTS] [CONCURRENCY] > results.txt
# Prints one "page status seconds" line per request; the caller turns it into p50/p95.
set -u
BASE=${1:?base url}
COMPANY=${2:?company}
USER=${3:?user}
PASS=${4:?password}
REQ=${5:-60}
PAR=${6:-3}

JAR=$(mktemp)
trap 'rm -f "$JAR"' EXIT

login_page=$(curl -s -c "$JAR" "$BASE/Account/Login?company=$COMPANY")
token=$(printf '%s' "$login_page" | grep -o 'name="__RequestVerificationToken"[^>]*value="[^"]*"' | sed 's/.*value="//; s/"$//')
if [ -z "$token" ]; then echo "no antiforgery token on the login page" >&2; exit 1; fi

code=$(curl -s -b "$JAR" -c "$JAR" -o /dev/null -w '%{http_code}' \
  -d "company=$COMPANY" -d "userName=$USER" -d "password=$PASS" \
  -d "__RequestVerificationToken=$token" "$BASE/Account/Login")
if [ "$code" != "200" ]; then echo "login failed with $code" >&2; exit 1; fi

pages=(/Sales /Finance/TrialBalance /Finance/Journals /Import)
i=0
while [ "$i" -lt "$REQ" ]; do
  pids=()
  for _ in $(seq 1 "$PAR"); do
    page=${pages[$((i % ${#pages[@]}))]}
    ( out=$(curl -s -b "$JAR" -o /dev/null -w '%{http_code} %{time_total}' "$BASE$page"); echo "$page $out" ) &
    pids+=($!)
    i=$((i + 1))
    [ "$i" -ge "$REQ" ] && break
  done
  for pid in "${pids[@]}"; do wait "$pid"; done
done
