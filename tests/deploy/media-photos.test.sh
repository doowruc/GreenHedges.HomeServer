#!/usr/bin/env bash
# Tests for deploy/media-server/photos/media-photos.sh, with stand-ins for ImageMagick, exiftool and flock, so it needs
# none of them installed (and never touches a real share). Run by CI; locally: bash tests/deploy/media-photos.test.sh
set -euo pipefail

SCRIPT="$(cd "$(dirname "$0")/../.." && pwd)/deploy/media-server/photos/media-photos.sh"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
FAILURES=0

check() { # check <description> <command...>
  local what="$1"; shift
  if "$@"; then echo "ok   $what"; else echo "FAIL $what"; FAILURES=$((FAILURES + 1)); fi
}

# Stand-ins on PATH. magick copies its input (the first argument that's a file) to its output (the last argument);
# exiftool, with EXIFTOOL_FAILS=1, does what the real one did on the SMB share when its rename failed: the file it was
# writing is gone, and it exits 1.
mkdir -p "$WORK/bin"
cat >"$WORK/bin/magick" <<'EOF'
#!/usr/bin/env bash
out="${!#}"
for a in "$@"; do [ -f "$a" ] && { cp "$a" "$out"; exit 0; }; done
exit 1
EOF
cat >"$WORK/bin/exiftool" <<'EOF'
#!/usr/bin/env bash
[ "${EXIFTOOL_FAILS:-0}" = 1 ] || exit 0
rm -f -- "${!#}"
echo "Error renaming temporary file to ${!#}" >&2
exit 1
EOF
printf '#!/bin/sh\nexit 0\n' >"$WORK/bin/flock"
chmod +x "$WORK/bin/"*

run_job() { # run_job <case folder> [VAR=value...] [-- script arguments]; its exit status in $STATUS
  local dir="$1"; shift
  local vars=()
  while [ $# -gt 0 ] && [ "$1" != -- ]; do vars+=("$1"); shift; done
  [ $# -gt 0 ] && shift
  STATUS=0
  env PATH="$WORK/bin:$PATH" PHOTOS_SOURCE="$dir/src" PHOTOS_TARGET="$dir/tv" PHOTOS_CHECK_MOUNTS=0 \
    PHOTOS_LOCK_DIR="$dir" TMPDIR="$dir/tmp" PHOTOS_JOBS=1 HEARTBEAT_PING_URL= ${vars[@]+"${vars[@]}"} \
    bash "$SCRIPT" "$@" >"$dir/out.log" 2>&1 || STATUS=$?
}
new_case() { # new_case <name>: a source with two photos
  local dir="$WORK/$1"
  mkdir -p "$dir/src/2006" "$dir/tv" "$dir/tmp"
  printf 'photo one' >"$dir/src/2006/one.jpg"
  printf 'photo two' >"$dir/src/2006/two.jpg"
  echo "$dir"
}

# 1. Converts every photo, each copy with its original's modified time.
d="$(new_case converts)"
run_job "$d"
check "a clean run succeeds" [ "$STATUS" = 0 ]
check "each photo has a copy with content" [ -s "$d/tv/2006/one.jpg.jpg" -a -s "$d/tv/2006/two.jpg.jpg" ]
check "the copy has the original's modified time" [ ! "$d/tv/2006/one.jpg.jpg" -nt "$d/src/2006/one.jpg" ]
check "no tmp files are left on the share" [ -z "$(find "$d/tv" -name '.*.tmp.jpg')" ]

# 2. When exiftool loses the file (as it did on the share), no empty copy is left, and the run fails.
d="$(new_case exiftool-fails)"
run_job "$d" EXIFTOOL_FAILS=1
check "a run where exiftool loses the file fails" [ "$STATUS" != 0 ]
check "it leaves no empty copy" [ -z "$(find "$d/tv" -name '*.jpg' -size 0)" ]
check "it names the photo that failed" grep -q 'Could not convert' "$d/out.log"
# The next night (exiftool fine again) the photos are converted.
run_job "$d"
check "the next run converts them" [ "$STATUS" = 0 -a -s "$d/tv/2006/one.jpg.jpg" ]

# 3. An empty copy left by an older version of the job is converted again, not kept as up to date.
d="$(new_case empty-copy)"
mkdir -p "$d/tv/2006"
: >"$d/tv/2006/one.jpg.jpg"
touch -r "$d/src/2006/one.jpg" "$d/tv/2006/one.jpg.jpg"
run_job "$d" -- --dry-run
check "a dry run counts the empty copy as to convert" grep -q '2 to convert' "$d/out.log"
run_job "$d"
check "a run replaces the empty copy" [ "$STATUS" = 0 -a -s "$d/tv/2006/one.jpg.jpg" ]

echo
[ "$FAILURES" = 0 ] && echo "All passed." || { echo "$FAILURES failed."; exit 1; }
