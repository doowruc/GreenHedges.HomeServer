#!/usr/bin/env bash
# One-off setup on the Mac for one service: backup SSH key, the pull script, and a daily launchd job.
#   deploy/mac/install-backup-pull.sh <libre|weather|vehicle-manager|pay-and-pensions|utilities|presents|sure|freshrss>
# Safe to re-run (updates the script and job, keeps the existing key).
# After every run, run the pull once by hand (it prints the command): Bitdefender asks to allow a changed script
# the first time it runs, and if nobody answers at 09:00 it blocks it and the pull fails.
# Reads, from the environment or deploy/local.env, for the service's prefix P (LIBRECOLLECTOR,
# WEATHERCOLLECTOR, VEHICLEMANAGER, PAYANDPENSIONS, UTILITIES, PRESENTS, SURE or FRESHRSS): P_USER and P_HOST (else COLLECTORS_USER /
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
  *) echo "Usage: deploy/mac/install-backup-pull.sh <libre|weather|vehicle-manager|pay-and-pensions|utilities|presents|sure|freshrss>" >&2; exit 2 ;;
esac
P="$(echo "$NAME" | tr '[:lower:]' '[:upper:]')"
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

if [ ! -f "$KEY" ]; then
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
echo "Then run a pull now, so Bitdefender asks to allow the new script while you are here (not at 09:00, when nobody answers):"
echo
echo "$BIN"

exit
}
