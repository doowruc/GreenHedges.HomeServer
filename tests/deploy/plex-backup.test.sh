#!/usr/bin/env bash
# Tests for deploy/media-server/plex/plex-backup.sh, with stand-ins for docker (Plex's SQLite in the container), age
# and curl, so it needs none of them and never touches a real Plex or bucket. Run by CI; locally:
# bash tests/deploy/plex-backup.test.sh
set -euo pipefail

SCRIPT="$(cd "$(dirname "$0")/../.." && pwd)/deploy/media-server/plex/plex-backup.sh"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
FAILURES=0
SERVER="Library/Application Support/Plex Media Server"
DATABASES="$SERVER/Plug-in Support/Databases"

check() { # check <description> <command...>
  local what="$1"; shift
  if "$@"; then echo "ok   $what"; else echo "FAIL $what"; FAILURES=$((FAILURES + 1)); fi
}

# Stand-ins on PATH. docker handles `compose -f <file> exec -T --user plex plex <command...>` with the container's
# /config mapped to $STUB_CONFIG: mkdir, and Plex's SQLite doing .backup (a copy) or the integrity check (prints
# $STUB_INTEGRITY, "ok" by default). age copies its input to --output. curl logs its arguments and what came on stdin.
mkdir -p "$WORK/bin"
cat >"$WORK/bin/docker" <<'EOF'
#!/usr/bin/env bash
while [ $# -gt 0 ] && [ "$1" != plex ] || [ "${2:-}" = plex ]; do shift; done
shift # the service name
map() { printf '%s' "${1/#\/config/$STUB_CONFIG}"; }
case "$1" in
  mkdir) shift; mkdir "$1" "$(map "$2")" ;;
  */"Plex SQLite")
    db="$(map "$2")"
    case "$3" in
      .backup*) dest="${3#.backup \'}"; dest="${dest%\'}"; cp "$db" "$(map "$dest")" ;;
      PRAGMA*) printf '%s\r\n' "${STUB_INTEGRITY:-ok}" ;;
      *) exit 1 ;;
    esac ;;
  *) exit 1 ;;
esac
EOF
cat >"$WORK/bin/age" <<'EOF'
#!/usr/bin/env bash
while [ $# -gt 1 ]; do case "$1" in --output) out="$2"; shift 2 ;; --recipient) shift 2 ;; *) shift ;; esac; done
cp "$1" "$out"
EOF
cat >"$WORK/bin/curl" <<'EOF'
#!/usr/bin/env bash
{ printf '%s\n' "ARGS $*"; [ -t 0 ] || sed 's/^/STDIN /'; } >>"$STUB_CURL_LOG"
EOF
chmod +x "$WORK/bin/"*

new_case() { # new_case <name>: a Plex config folder with both databases and the settings, and empty backup folders
  local dir="$WORK/$1"
  mkdir -p "$dir/config/$DATABASES" "$dir/config/$SERVER/Plug-in Support/Preferences" \
    "$dir/config/$SERVER/Plug-in Support/Data" "$dir/config/backup-staging" "$dir/backups"
  printf 'library' >"$dir/config/$DATABASES/com.plexapp.plugins.library.db"
  printf 'blobs' >"$dir/config/$DATABASES/com.plexapp.plugins.library.blobs.db"
  printf 'old copy' >"$dir/config/$DATABASES/com.plexapp.plugins.library.db-2026-12-01"
  printf '<Preferences/>' >"$dir/config/$SERVER/Preferences.xml"
  printf 'agent' >"$dir/config/$SERVER/Plug-in Support/Preferences/agent.xml"
  : >"$dir/curl.log"
  echo "$dir"
}
run_backup() { # run_backup <case folder> [VAR=value...]; its exit status in $STATUS
  local dir="$1"; shift
  STATUS=0
  env PATH="$WORK/bin:$PATH" PLEX_COMPOSE=/dev/null PLEX_CONFIG="$dir/config" PLEX_BACKUPS="$dir/backups" \
    STUB_CONFIG="$dir/config" STUB_CURL_LOG="$dir/curl.log" HEARTBEAT_PING_URL=https://hc.invalid/check \
    OFFSITE_BUCKET= "$@" bash "$SCRIPT" </dev/null >"$dir/out.log" 2>&1 || STATUS=$?
}
backups() { ls "$1/backups" | grep -c '^plex-.*\.tar\.gz$' || true; }
has_member() { tar -tzf "$(ls -1 "$1"/backups/plex-*.tar.gz | sort | tail -1)" | grep -qFx -- "$2"; } # has_member <case> <path>

# 1. A backup holds the database copies and the settings, at their paths under the config folder, and nothing else.
d="$(new_case packs)"
run_backup "$d"
check "a backup succeeds" [ "$STATUS" = 0 ]
check "it writes one backup" [ "$(backups "$d")" = 1 ]
check "it holds the library database" has_member "$d" "$DATABASES/com.plexapp.plugins.library.db"
check "it holds the blobs database" has_member "$d" "$DATABASES/com.plexapp.plugins.library.blobs.db"
check "it holds Preferences.xml" has_member "$d" "$SERVER/Preferences.xml"
check "it holds the agents' settings" has_member "$d" "$SERVER/Plug-in Support/Preferences/agent.xml"
check "it leaves out Plex's own dated copies" bash -c '! tar -tzf "$1"/backups/plex-*.tar.gz | grep -q -- "-2026-12-01"' _ "$d"
check "the staging folder is emptied" [ -z "$(ls -A "$d/config/backup-staging")" ]
check "no tmp files are left" [ -z "$(ls -A "$d/backups" | grep '^\.' || true)" ]
check "it pings success, not /fail" grep -qx 'ARGS .*https://hc.invalid/check' "$d/curl.log"

# 2. A copy that fails the integrity check fails the backup: no backup, a /fail ping, the staging folder emptied.
d="$(new_case integrity)"
run_backup "$d" STUB_INTEGRITY="*** in database main *** Page 7 is never used"
check "a corrupt copy fails the backup" [ "$STATUS" != 0 ]
check "it writes no backup" [ "$(backups "$d")" = 0 ]
check "it pings /fail" grep -q 'https://hc.invalid/check/fail' "$d/curl.log"
check "it says which database" grep -q 'integrity check failed: com.plexapp.plugins.library.db' "$d/out.log"
check "the staging folder is emptied after a failure" [ -z "$(ls -A "$d/config/backup-staging")" ]

# 3. The newest seven are kept.
d="$(new_case prunes)"
for day in 01 02 03 04 05 06 07 08; do : >"$d/backups/plex-202611${day}T053000Z.tar.gz"; done
run_backup "$d"
check "seven backups are kept" [ "$(backups "$d")" = 7 ]
check "the oldest go" [ ! -e "$d/backups/plex-20261102T053000Z.tar.gz" ]

# 4. The off-site copy: encrypted, to plex/ in the bucket, the key on stdin rather than the command line.
d="$(new_case offsite)"
run_backup "$d" OFFSITE_BUCKET=test-bucket OFFSITE_REGION=eu-west-2 OFFSITE_ACCESS_KEY_ID=AKIATEST \
  OFFSITE_SECRET_ACCESS_KEY=not-a-real-secret OFFSITE_AGE_RECIPIENT=age1test
check "a backup with an off-site copy succeeds" [ "$STATUS" = 0 ]
check "it uploads the encrypted copy to plex/" \
  grep -qE '^ARGS .*-T .*\.age\.tmp https://test-bucket\.s3\.eu-west-2\.amazonaws\.com/plex/plex-[0-9TZ]+\.tar\.gz\.age$' "$d/curl.log"
check "the secret key isn't on the command line" bash -c '! grep "^ARGS" "$1" | grep -q not-a-real-secret' _ "$d/curl.log"
check "the secret key goes on stdin" grep -q '^STDIN user = "AKIATEST:not-a-real-secret"' "$d/curl.log"
check "the encrypted file is removed" [ -z "$(ls -A "$d/backups" | grep '\.age' || true)" ]

# 5. An off-site setting missing fails the backup rather than skipping the copy.
d="$(new_case offsite-incomplete)"
run_backup "$d" OFFSITE_BUCKET=test-bucket OFFSITE_REGION=eu-west-2 OFFSITE_ACCESS_KEY_ID=AKIATEST \
  OFFSITE_SECRET_ACCESS_KEY=not-a-real-secret
check "a missing age recipient fails the backup" [ "$STATUS" != 0 ]
check "it names the missing setting" grep -q 'OFFSITE_AGE_RECIPIENT' "$d/out.log"

echo
[ "$FAILURES" = 0 ] && echo "All passed." || { echo "$FAILURES failed."; exit 1; }
