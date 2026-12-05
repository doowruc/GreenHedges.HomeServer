#!/usr/bin/env bash
# One-off setup on the Mac for one service: backup SSH key, the pull script, and a daily launchd job.
#   deploy/mac/install-backup-pull.sh <libre|weather|vehicle-manager|pay-and-pensions|utilities|presents|sure|freshrss|plex|home-assistant>
# Safe to re-run (updates the script and job, keeps the existing key).
# On a re-run it then runs the pull once: Little Snitch asks about a changed script the first time it connects, and
# if nobody answers at 09:00 the alert times out, the connection is denied and the pull fails. On a first run (new
# key) the host doesn't accept the key yet, so it prints the command to run once the authorized_keys line is in.
# Reads, from the environment or deploy/local.env, for the service's prefix P (LIBRECOLLECTOR,
# WEATHERCOLLECTOR, VEHICLEMANAGER, PAYANDPENSIONS, UTILITIES, PRESENTS, SURE, FRESHRSS, PLEX or HOME_ASSISTANT): P_USER and P_HOST (else COLLECTORS_USER /
# COLLECTORS_HOST), and optionally P_BACKUP_DIR and P_LAUNCHD_LABEL. It saves them in
# ~/.config/<collector>/backup-pull.env, which the pull script reads.
set -euo pipefail

# Braces make bash read the whole script before running it, so editing the file mid-run can't break a run.
{

REPO="$(cd "$(dirname "$0")/../.." && pwd)"
if [ -f "$REPO/deploy/local.env" ]; then . "$REPO/deploy/local.env"; fi

# Each service gets its own key (the host limits a key to one backups folder) and its own time.
case "${1:-}" in
  libre)   NAME=librecollector;   TITLE=LibreCollector;   MINUTE=0 ;;
  weather) NAME=weathercollector; TITLE=WeatherCollector; MINUTE=10 ;;
  vehicle-manager) NAME=vehiclemanager; TITLE=VehicleManager; MINUTE=20 ;;
  pay-and-pensions) NAME=payandpensions; TITLE=PayAndPensions; MINUTE=30 ;;
  utilities) NAME=utilities; TITLE=Utilities; MINUTE=40 ;;
  presents) NAME=presents; TITLE=Presents; MINUTE=50 ;;
  sure) NAME=sure; TITLE=Sure; MINUTE=55 ;;
  freshrss) NAME=freshrss; TITLE=FreshRSS; MINUTE=5 ;;
  plex) NAME=plex; TITLE=Plex; MINUTE=15 ;;
  home-assistant) NAME=home-assistant; TITLE=HomeAssistant; MINUTE=25 ;;
  *) echo "Usage: deploy/mac/install-backup-pull.sh <libre|weather|vehicle-manager|pay-and-pensions|utilities|presents|sure|freshrss|plex|home-assistant>" >&2; exit 2 ;;
esac
P="$(echo "$NAME" | tr '[:lower:]-' '[:upper:]_')"   # home-assistant -> HOME_ASSISTANT
setting() { local v="${P}_$1" c="COLLECTORS_$1"; echo "${!v:-${!c:-}}"; }

LABEL_VAR="${P}_LAUNCHD_LABEL"; LABEL="${!LABEL_VAR:-local.$NAME.pull-backups}"
DEST_VAR="${P}_BACKUP_DIR";     DEST="${!DEST_VAR:-$HOME/Backups/$TITLE}"
REMOTE_USER="$(setting USER)"
HOST="$(setting HOST)"
[ -n "$REMOTE_USER" ] && [ -n "$HOST" ] || {
  echo "Set ${P}_USER and ${P}_HOST (or COLLECTORS_USER and COLLECTORS_HOST) in deploy/local.env or the environment" >&2; exit 2; }

KEY="$HOME/.ssh/${NAME}_backup"
BIN="$HOME/.local/bin/$NAME-pull-backups"
PLIST="$HOME/Library/LaunchAgents/$LABEL.plist"
LOG="$HOME/Library/Logs/$NAME-pull-backups.log"

NEW_KEY=false
if [ ! -f "$KEY" ]; then
  NEW_KEY=true
  # No passphrase: the job runs unattended. The host limits this key to read-only rsync of the backups folder.
  ssh-keygen -q -t ed25519 -N "" -C "$NAME-backup-pull" -f "$KEY"
fi

mkdir -p "$(dirname "$BIN")" "$HOME/Library/LaunchAgents" "$HOME/.config/$NAME"
install -m 0755 "$REPO/deploy/mac/pull-backups.sh" "$BIN"

# The pull script reads its settings from here, so it runs the same from launchd and from a terminal.
CONFIG="$HOME/.config/$NAME/backup-pull.env"
install -m 0600 /dev/null "$CONFIG"
printf 'BACKUP_USER=%q\nBACKUP_HOST=%q\nBACKUP_DIR=%q\n' "$REMOTE_USER" "$HOST" "$DEST" > "$CONFIG"

cat > "$PLIST" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key><string>$LABEL</string>
  <key>ProgramArguments</key><array><string>$BIN</string></array>
  <!-- Daily at 09:$(printf '%02d' "$MINUTE"); if the Mac was asleep, launchd runs it once on wake. -->
  <key>StartCalendarInterval</key><dict><key>Hour</key><integer>9</integer><key>Minute</key><integer>$MINUTE</integer></dict>
  <key>StandardOutPath</key><string>$LOG</string>
  <key>StandardErrorPath</key><string>$LOG</string>
</dict>
</plist>
PLIST

launchctl bootout "gui/$(id -u)/$LABEL" 2>/dev/null || true
launchctl bootstrap "gui/$(id -u)" "$PLIST"

echo "Installed $BIN and launchd job $LABEL (pulls $REMOTE_USER@$HOST into $DEST; settings: $CONFIG; log: $LOG)."
echo
echo "Add this line to ~/.ssh/authorized_keys for $REMOTE_USER on the host (one line):"
echo
echo "command=\"/usr/bin/rrsync -ro /var/lib/$NAME/backups/\",restrict $(cat "$KEY.pub")"
echo

# Run the new script now, so Little Snitch asks about it while someone is here to allow it (see the header).
if $NEW_KEY; then
  echo "Once that line is in, run a pull straight away, so Little Snitch asks about the new script while you are here:"
  echo
  echo "$BIN"
else
  echo "Running a pull now, so Little Snitch asks about the new script while you are here (allow it if it does):"
  echo
  "$BIN" || echo "The pull failed: see above, fix it, then run $BIN" >&2
fi

exit
}
