#!/usr/bin/env bash
# Plex's nightly backup: consistent copies of its two databases (SQLite's online backup, run by Plex's own SQLite inside
# the container while Plex keeps running), each integrity-checked, packed with its settings into
# /var/lib/plex/backups (7 kept), an age-encrypted copy to the off-site S3 bucket, and a healthchecks.io ping. Installed
# as /opt/media-server/plex-backup.sh by deploy-media-server.sh; run as root by plex-backup.service (plex-backup.timer,
# nightly). Settings in /etc/media-server/backup.env (backup.env.example).
#
# The backup is plex-<UTC time>.tar.gz (the Mac's backup pull picks it up by its name). Its paths are those under
# /var/lib/plex/config, so restoring is unpacking it there (HOST-SETUP.md, "Restoring Plex"):
#   Library/Application Support/Plex Media Server/Preferences.xml          settings, identity, sign-in token
#   …/Plug-in Support/Databases/com.plexapp.plugins.library.db              libraries, watched state, history
#   …/Plug-in Support/Databases/com.plexapp.plugins.library.blobs.db        the database's large values
#   …/Plug-in Support/Preferences, …/Plug-in Support/Data                   the agents' settings
# Not Metadata, Media, Cache, Codecs, Drivers or Logs (Plex fetches or remakes them), nor Plex's own dated database
# copies. PLEX_COMPOSE, PLEX_CONFIG, PLEX_BACKUPS and PLEX_BACKUPS_KEPT override the defaults (the tests use them).
set -euo pipefail
umask 027

COMPOSE_FILE="${PLEX_COMPOSE:-/opt/plex/compose.yaml}"
CONFIG_DIR="${PLEX_CONFIG:-/var/lib/plex/config}"
BACKUP_DIR="${PLEX_BACKUPS:-/var/lib/plex/backups}"
KEEP="${PLEX_BACKUPS_KEPT:-7}"
NAME="plex-$(date -u +%Y%m%dT%H%M%SZ).tar.gz"
TMP="$BACKUP_DIR/.$NAME.tmp"
ENCRYPTED="$BACKUP_DIR/.$NAME.age.tmp"

SERVER="Library/Application Support/Plex Media Server"
DATABASES="$SERVER/Plug-in Support/Databases"
DBS=(com.plexapp.plugins.library.db com.plexapp.plugins.library.blobs.db)
# The staging folder is inside Plex's config folder, so the container can write it: /config there, CONFIG_DIR here.
STAGE="$CONFIG_DIR/backup-staging"
STAGE_IN_CONTAINER="/config/backup-staging"
PLEX_SQLITE="/usr/lib/plexmediaserver/Plex SQLite"

# healthchecks.io: /start, then success or /fail with the reason, so a missed or failed night emails.
ping_heartbeat() {
  [ -n "${HEARTBEAT_PING_URL:-}" ] || return 0
  curl -fsS -m 10 --retry 3 -o /dev/null --data-raw "$2" "$HEARTBEAT_PING_URL$1" || echo "Heartbeat ping failed" >&2
}
fail() {
  trap - ERR
  echo "Backup failed: $1" >&2
  ping_heartbeat /fail "$1"
  exit 1
}
clean_stage() { rm -rf -- "${STAGE:?}/Library"; }
trap 'fail "command at line $LINENO exited with $?"' ERR
trap 'rm -f "$TMP" "$ENCRYPTED"; clean_stage' EXIT

# Plex's SQLite in the container, as Plex's own user, so the copies are Plex's files and Plex's build reads its own
# extensions (its full-text search) for the integrity check.
plex_sqlite() { docker compose -f "$COMPOSE_FILE" exec -T --user plex plex "$PLEX_SQLITE" "$@"; }

ping_heartbeat /start ""
[ -d "$BACKUP_DIR" ] || fail "no backups folder $BACKUP_DIR"
[ -d "$STAGE" ] || fail "no staging folder $STAGE"
[ -f "$CONFIG_DIR/$SERVER/Preferences.xml" ] || fail "Plex isn't set up yet (no Preferences.xml)"

# The copies, in the same layout as the live files, in the staging folder.
clean_stage
docker compose -f "$COMPOSE_FILE" exec -T --user plex plex mkdir -p "$STAGE_IN_CONTAINER/$DATABASES" ||
  fail "can't reach the Plex container"
for db in "${DBS[@]}"; do
  [ -f "$CONFIG_DIR/$DATABASES/$db" ] || fail "no $db"
  # SQLite's online backup: a consistent snapshot while Plex goes on writing.
  plex_sqlite "/config/$DATABASES/$db" ".backup '$STAGE_IN_CONTAINER/$DATABASES/$db'" || fail "copying $db failed"
  [ -s "$STAGE/$DATABASES/$db" ] || fail "the copy of $db is missing or empty"
  # A sound database, not just a file.
  check="$(plex_sqlite "$STAGE_IN_CONTAINER/$DATABASES/$db" 'PRAGMA integrity_check;' | tr -d '\r')" ||
    fail "integrity check of $db couldn't run"
  [ "$check" = ok ] || fail "integrity check failed: $db: $(printf '%s' "$check" | head -3)"
done

# The copies from the staging folder, the settings from the live folder (they're small files Plex writes whole).
tar -czf "$TMP" \
  -C "$STAGE" "${DBS[@]/#/$DATABASES/}" \
  -C "$CONFIG_DIR" "$SERVER/Preferences.xml" "$SERVER/Plug-in Support/Preferences" "$SERVER/Plug-in Support/Data" ||
  fail "tar failed"
gzip -t "$TMP" || fail "gzip can't read back $NAME"
mv "$TMP" "$BACKUP_DIR/$NAME"
clean_stage
SIZE="$(du -h "$BACKUP_DIR/$NAME" | cut -f1)"
echo "Backed up $NAME ($SIZE)"

# The newest $KEEP stay. Names sort by time.
ls -1 "$BACKUP_DIR"/plex-*.tar.gz | sort -r | tail -n +"$((KEEP + 1))" | while read -r old; do
  rm -f -- "$old" && echo "Removed $(basename "$old")"
done

if [ -n "${OFFSITE_BUCKET:-}" ]; then
  for setting in OFFSITE_REGION OFFSITE_ACCESS_KEY_ID OFFSITE_SECRET_ACCESS_KEY OFFSITE_AGE_RECIPIENT; do
    [ -n "${!setting:-}" ] || fail "OFFSITE_BUCKET is set but $setting isn't"
  done
  KEY="${OFFSITE_PREFIX:-plex}/$NAME.age"
  # Encrypted: Preferences.xml holds Plex's sign-in token.
  age --recipient "$OFFSITE_AGE_RECIPIENT" --output "$ENCRYPTED" "$BACKUP_DIR/$NAME"
  # A plain PutObject, signed by curl itself (SigV4): the user may do nothing else (deploy/aws/offsite.yaml). The key
  # goes in on stdin, not the command line, so other users can't see it in ps.
  printf 'user = "%s:%s"\n' "$OFFSITE_ACCESS_KEY_ID" "$OFFSITE_SECRET_ACCESS_KEY" |
    curl -K - -sS --fail-with-body --connect-timeout 30 -m 900 --retry 3 -o /dev/null \
      --aws-sigv4 "aws:amz:$OFFSITE_REGION:s3" \
      -H "x-amz-content-sha256: $(sha256sum "$ENCRYPTED" | cut -d' ' -f1)" \
      -T "$ENCRYPTED" "https://$OFFSITE_BUCKET.s3.$OFFSITE_REGION.amazonaws.com/$KEY" ||
    fail "off-site upload of $NAME failed"
  echo "Off-site copy uploaded: s3://$OFFSITE_BUCKET/$KEY"
else
  echo "Off-site copy skipped: OFFSITE_BUCKET is not set" >&2
fi

ping_heartbeat "" "Backed up $NAME ($SIZE)"
