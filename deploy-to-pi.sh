#!/bin/bash
# Builds the arcade on this Mac and puts it on the Pi, without building on the Pi
# (building there pulls its power supply into low voltage).
#
#   ./deploy-to-pi.sh            # stage the build; the arcade's menu offers it as an update
#   ./deploy-to-pi.sh --now      # install it straight away and restart the arcade (ends any game)
#   PI=pi@pi.local ./deploy-to-pi.sh
#
# Copies the source (tracked files, so the Pi's copy matches) either way. By default the built
# program files go to ~/arcade-update on the Pi with a manifest naming the commit, the number of
# commits since the build that's live, and every game in the catalog. The menu notices it within
# a couple of seconds and asks whoever's there (Green installs, Red waits until after the next
# game), and installs it by itself once the menu has sat untouched for ten minutes. Installing
# keeps the previous program files in ~/arcade-backup, as --now does.
set -euo pipefail
PI=${PI:-pi@192.168.1.224}
NOW=false
[ "${1:-}" = "--now" ] && NOW=true
cd "$(dirname "$0")"
BIN=pigames/All/bin/Debug/net7.0

echo "== Building on the Mac"
dotnet build All/All.csproj -c Debug -nologo -v quiet | grep -E " error |Build succeeded" || true
OUT=All/bin/Debug/net7.0
[ -f "$OUT/All.dll" ] || { echo "Build output missing"; exit 1; }

echo "== Writing the manifest"
COMMIT=$(git rev-parse --short HEAD)
git diff --quiet HEAD || COMMIT="$COMMIT-dirty"
LIVE=$(ssh "$PI" "cat $BIN/arcade-build.json 2>/dev/null" | python3 -c 'import json,sys
try: print(json.load(sys.stdin)["commit"].removesuffix("-dirty"))
except Exception: pass' || true)
CHANGES=-1
if [ -n "$LIVE" ] && git cat-file -e "$LIVE^{commit}" 2>/dev/null; then
  CHANGES=$(git rev-list --count "$LIVE..HEAD")
fi
MANIFEST=$(mktemp)
grep -o 'Game("[^"]*"' All/Catalog.cs | sed 's/^Game("//; s/"$//' |
  python3 -c 'import json,sys,datetime
games=[l.strip() for l in sys.stdin if l.strip()]
commit,changes=sys.argv[1],int(sys.argv[2])
stamp=datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
print(json.dumps({"id":f"{commit}-{stamp}","commit":commit,"changes":changes,"games":games}))' "$COMMIT" "$CHANGES" > "$MANIFEST"
echo "   $COMMIT, $(python3 -c 'import json,sys; m=json.load(open(sys.argv[1])); print(len(m["games"]), "games,", m["changes"], "commits since", sys.argv[2] or "unknown")' "$MANIFEST" "$LIVE")"

echo "== Copying source"
git ls-files -z | rsync -a --from0 --files-from=- ./ "$PI":pigames/

if $NOW; then
  echo "== Backing up the Pi's current program files"
  ssh "$PI" "mkdir -p ~/arcade-backup && cp ~/$BIN/*.dll ~/arcade-backup/"
  echo "== Copying program files"
  rsync -a "$OUT"/*.dll "$OUT"/*.pdb "$OUT"/*.json "$PI":$BIN/
  rsync -a "$MANIFEST" "$PI":$BIN/arcade-build.json
  ssh "$PI" 'rm -rf ~/arcade-update' # Anything staged is older than this.
  echo "== Restarting the arcade"
  ssh "$PI" 'systemctl --user restart arcade; sleep 8; systemctl --user is-active arcade; vcgencmd get_throttled'
else
  echo "== Staging the update"
  ssh "$PI" 'rm -rf ~/arcade-update.tmp && mkdir -p ~/arcade-update.tmp/files'
  rsync -a "$OUT"/*.dll "$OUT"/*.pdb "$OUT"/*.json "$PI":arcade-update.tmp/files/
  rsync -a "$MANIFEST" "$PI":arcade-update.tmp/manifest.json
  # Swap it in whole, so the menu never sees a half-copied update.
  ssh "$PI" 'rm -rf ~/arcade-update && mv ~/arcade-update.tmp ~/arcade-update'
  echo "Staged. The arcade's menu will offer it; it installs by itself after 10 idle minutes at the menu."
  echo "Watch for it: ssh $PI 'journalctl --user -u arcade -f | grep -i update'"
fi
rm -f "$MANIFEST"
echo "Done."
