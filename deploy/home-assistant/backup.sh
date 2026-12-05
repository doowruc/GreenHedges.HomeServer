#!/usr/bin/env bash
# Home Assistant's nightly backup: a copy of HA's own newest automatic backup (already encrypted with HA's backup key)
# into /var/lib/home-assistant/backups (7 kept), an age-encrypted copy to the off-site S3 bucket, and a healthchecks.io
# ping. Installed as /opt/home-assistant/backup.sh by deploy-home-assistant.sh; run as root by
# home-assistant-backup.service (home-assistant-backup.timer, nightly at 06:30). Settings in
# /etc/home-assistant/backup.env (backup.env.example).
#
# HA makes the backup itself (Settings → System → Backups: daily at a time it picks, 7 kept, in its config folder's
# backups/, which only root can read), so this doesn't stop or touch HA. It fails if HA's newest backup is more than
# HA_BACKUP_MAX_AGE_HOURS old, so a night HA's own backup didn't run alerts too. The copy is
# home-assistant-<UTC time>.tar.gz (the Mac's backup pull picks it up by its name): HA's backup tar, gzipped only so it
# has the same kind of name as the other services' (its parts are already compressed and encrypted, so it barely
# shrinks). Restoring: HOST-SETUP.md, "Restoring". HA_BACKUPS_SOURCE, HA_BACKUPS, HA_BACKUPS_KEPT and
# HA_BACKUP_MAX_AGE_HOURS override the defaults, e.g. to try it on a dev machine.
set -euo pipefail
umask 027

SOURCE_DIR="${HA_BACKUPS_SOURCE:-/var/lib/home-assistant/config/backups}"
BACKUP_DIR="${HA_BACKUPS:-/var/lib/home-assistant/backups}"
KEEP="${HA_BACKUPS_KEPT:-7}"
MAX_AGE_HOURS="${HA_BACKUP_MAX_AGE_HOURS:-20}"   # at 06:30 a fresh one is 1-2 h old; one missed night makes it ~25
NAME="home-assistant-$(date -u +%Y%m%dT%H%M%SZ).tar.gz"
TMP="$BACKUP_DIR/.$NAME.tmp"
ENCRYPTED="$BACKUP_DIR/.$NAME.age.tmp"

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
trap 'fail "command at line $LINENO exited with $?"' ERR
trap 'rm -f "$TMP" "$ENCRYPTED"' EXIT

ping_heartbeat /start ""
[ -d "$BACKUP_DIR" ] || fail "no backups folder $BACKUP_DIR"
[ -d "$SOURCE_DIR" ] || fail "no HA backups folder $SOURCE_DIR (are HA's automatic backups set up?)"

# HA's newest backup, by modification time (HA names its files after the backup, not by a sortable time).
SOURCE="$(find "$SOURCE_DIR" -maxdepth 1 -type f -name '*.tar' -printf '%T@ %p\n' | sort -nr | head -1 | cut -d' ' -f2-)"
[ -n "$SOURCE" ] || fail "no HA backups in $SOURCE_DIR"
AGE_HOURS=$(( ($(date +%s) - $(stat -c %Y "$SOURCE")) / 3600 ))
[ "$AGE_HOURS" -lt "$MAX_AGE_HOURS" ] ||
  fail "HA's newest backup is $AGE_HOURS hours old ($(basename "$SOURCE")): its automatic backup didn't run"

# Read the whole tar (every part must be readable to the end) and its backup.json, which HA leaves unencrypted: the
# backup must be encrypted ("protected") and include Home Assistant itself. Prints what it found for the log.
ABOUT="$(python3 -I - "$SOURCE" <<'PY'
import json, sys, tarfile
with tarfile.open(sys.argv[1], "r:") as tar:
    meta = None
    for member in tar:
        data = tar.extractfile(member) if member.isfile() else None
        if data is None:
            continue
        content = data.read()
        if member.name.lstrip("./") == "backup.json":
            meta = json.loads(content)
if meta is None:
    sys.exit("no backup.json in the tar")
if not meta.get("protected"):
    sys.exit("the backup isn't encrypted (protected is false)")
if not meta.get("homeassistant"):
    sys.exit("the backup doesn't include Home Assistant")
print(f'{meta.get("name")}, {meta.get("date")}, HA {meta["homeassistant"].get("version")}')
PY
)" || fail "HA's newest backup can't be read: $(basename "$SOURCE")"

gzip -1 -c "$SOURCE" > "$TMP"
gzip -t "$TMP" || fail "gzip can't read back $NAME"
mv "$TMP" "$BACKUP_DIR/$NAME"
SIZE="$(du -h "$BACKUP_DIR/$NAME" | cut -f1)"
echo "Backed up $NAME ($SIZE): HA's $(basename "$SOURCE") ($ABOUT)"

# The newest $KEEP stay. Names sort by time.
ls -1 "$BACKUP_DIR"/home-assistant-*.tar.gz | sort -r | tail -n +"$((KEEP + 1))" | while read -r old; do
  rm -f -- "$old" && echo "Removed $(basename "$old")"
done

if [ -n "${OFFSITE_BUCKET:-}" ]; then
  for setting in OFFSITE_REGION OFFSITE_ACCESS_KEY_ID OFFSITE_SECRET_ACCESS_KEY OFFSITE_AGE_RECIPIENT; do
    [ -n "${!setting:-}" ] || fail "OFFSITE_BUCKET is set but $setting isn't"
  done
  KEY="${OFFSITE_PREFIX:-home-assistant}/$NAME.age"
  age --recipient "$OFFSITE_AGE_RECIPIENT" --output "$ENCRYPTED" "$BACKUP_DIR/$NAME"
  # A plain PutObject, signed by curl itself (SigV4): the user may do nothing else (deploy/aws/offsite.yaml). The key
  # goes in on stdin, not the command line, so other users can't see it in ps.
  printf 'user = "%s:%s"\n' "$OFFSITE_ACCESS_KEY_ID" "$OFFSITE_SECRET_ACCESS_KEY" |
    curl -K - -sS --fail-with-body --connect-timeout 30 -m 600 --retry 3 -o /dev/null \
      --aws-sigv4 "aws:amz:$OFFSITE_REGION:s3" \
      -H "x-amz-content-sha256: $(sha256sum "$ENCRYPTED" | cut -d' ' -f1)" \
      -T "$ENCRYPTED" "https://$OFFSITE_BUCKET.s3.$OFFSITE_REGION.amazonaws.com/$KEY" ||
    fail "off-site upload of $NAME failed"
  echo "Off-site copy uploaded: s3://$OFFSITE_BUCKET/$KEY"
else
  echo "Off-site copy skipped: OFFSITE_BUCKET is not set" >&2
fi

ping_heartbeat "" "Backed up $NAME ($SIZE)"
