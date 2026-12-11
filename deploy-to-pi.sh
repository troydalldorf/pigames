#!/bin/bash
# Builds the arcade on this Mac and puts it on the Pi, without building on the Pi
# (building there pulls its power supply into low voltage).
#
#   ./deploy-to-pi.sh            # stage the build; the arcade's menu offers it as an update
#   ./deploy-to-pi.sh --now      # install and restart as soon as no game is running (waits up to an hour)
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
BIN=pigames/All/bin/Debug/net8.0

echo "== Building on the Mac"
dotnet build All/All.csproj -c Debug -nologo -v quiet | grep -E " error |Build succeeded" || true
OUT=All/bin/Debug/net8.0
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

# The move from .NET 7 (bin/Debug/net7.0) to .NET 8 (net8.0) happens in a --now deploy: a staged one
# would be installed by the running .NET 7 menu into its own, old folder.
if ! $NOW && ! ssh "$PI" "test -d $BIN"; then
  echo "The Pi still runs the .NET 7 build. Deploy this one with --now: it moves the arcade to $BIN."
  exit 1
fi

echo "== Copying source"
git ls-files -z | rsync -a --from0 --files-from=- ./ "$PI":pigames/

if $NOW; then
  # Copied to the side first, then swapped in and restarted on the Pi once no game is running:
  # a game launched mid-copy could load new dlls against old ones, and a restart ends a game.
  echo "== Copying program files"
  ssh "$PI" 'rm -rf ~/arcade-now && mkdir -p ~/arcade-now/files'
  rsync -a "$OUT"/*.dll "$OUT"/*.pdb "$OUT"/*.json "$PI":arcade-now/files/
  rsync -a "$MANIFEST" "$PI":arcade-now/manifest.json
  echo "== Installing as soon as nobody's playing (checks every 5 s, up to an hour)"
  ssh "$PI" 'bash -s' <<'PI_EOF'
set -e
BIN=~/pigames/All/bin/Debug/net8.0
for i in $(seq 1 720); do
  last=$(journalctl --user -u arcade _PID=$(systemctl --user show -p MainPID --value arcade) --no-pager -o cat | grep -E "^(Starting |Exiting )" | grep -v "^Starting game" | tail -1)
  case "$last" in Starting*) [ "$i" = 1 ] && echo "   waiting: $last"; sleep 5;; *) break;; esac
done
case "$last" in Starting*) echo "Still playing after an hour; left in ~/arcade-now"; exit 1;; esac
# First .NET 8 deploy: start the new folder from the old one, which holds the native libraries, fonts
# and other files deploys don't copy. The old folder stays, to go back to.
OLD=~/pigames/All/bin/Debug/net7.0
[ -d "$BIN" ] || { cp -a "$OLD" "$BIN"; echo "   made $BIN from $OLD"; }
mkdir -p ~/arcade-backup && cp $BIN/*.dll ~/arcade-backup/
for f in ~/arcade-now/files/*; do cp "$f" "$BIN/$(basename "$f").new" && mv "$BIN/$(basename "$f").new" "$BIN/$(basename "$f")"; done
cp ~/arcade-now/manifest.json $BIN/arcade-build.json
rm -rf ~/arcade-now ~/arcade-update # Anything staged is older than this.
SERVICE=~/.config/systemd/user/arcade.service
if grep -q "/net7.0" "$SERVICE"; then
  sed -i.net7 's#/net7.0#/net8.0#g' "$SERVICE" && systemctl --user daemon-reload && echo "   service now runs $BIN (old unit kept as arcade.service.net7)"
fi
systemctl --user restart arcade; sleep 8; date; systemctl --user is-active arcade; vcgencmd get_throttled
PI_EOF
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
