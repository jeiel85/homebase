#!/usr/bin/env bash
# Runs a Gradle command and runs it again when it failed only because a Maven repository refused
# the download for a while.
#
# Input:  the command to run, e.g. `gradle-retry.sh ./gradlew --no-daemon bundlePlayRelease`.
#         GRADLE_RETRY_TRIES (default 3) and GRADLE_RETRY_WAIT (seconds, default 60, doubled each try).
# Output: the command's own output and exit status (of the last try).
#
# Why: on 2026-12-11 the v0.73.0 Release and v0.74.0 Play release builds both died while
# configuring the project, because repo.maven.apache.org answered "429 Too Many Requests"
# (Release and Play release start on the same tag at once and each downloads every dependency).
# A manual re-run a few minutes later passed both times. So: retry only when the log shows a
# repository status 429/5xx — a failing test or a compile error is not retried, it fails at once.
set -uo pipefail

tries="${GRADLE_RETRY_TRIES:-3}"
wait="${GRADLE_RETRY_WAIT:-60}"
log="$(mktemp)"
trap 'rm -f "$log"' EXIT

for ((i = 1; ; i++)); do
  "$@" 2>&1 | tee "$log"
  status="${PIPESTATUS[0]}"
  [ "$status" -eq 0 ] && exit 0

  # Only a repository that said "not now" is worth another try; anything else is a real failure.
  if ! grep -qE 'Received status code (429|50[0-9]) from server' "$log"; then
    exit "$status"
  fi
  if [ "$i" -ge "$tries" ]; then
    echo "::error::A Maven repository kept refusing downloads (429/5xx) after $tries tries. Re-run the job later."
    exit "$status"
  fi
  echo "::warning::A Maven repository refused a download (429/5xx). Try $((i + 1)) of $tries in ${wait}s."
  sleep "$wait"
  wait=$((wait * 2))
done
