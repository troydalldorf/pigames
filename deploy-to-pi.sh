#!/bin/bash
# Builds the arcade on this Mac and puts it on the Pi, without building on the Pi
# (building there pulls its power supply into low voltage).
#
#   ./deploy-to-pi.sh            # uses pi@192.168.1.224
#   PI=pi@pi.local ./deploy-to-pi.sh
#
# Copies the source (tracked files, so the Pi's copy matches) and the built program files,
# keeps the Pi's previous program files in ~/arcade-backup, then restarts the arcade.
set -euo pipefail
PI=${PI:-pi@192.168.1.224}
cd "$(dirname "$0")"

echo "== Building on the Mac"
dotnet build All/All.csproj -c Debug -nologo -v quiet | grep -E " error |Build succeeded" || true
OUT=All/bin/Debug/net7.0
[ -f "$OUT/All.dll" ] || { echo "Build output missing"; exit 1; }

echo "== Backing up the Pi's current program files"
ssh "$PI" 'mkdir -p ~/arcade-backup && cp ~/pigames/All/bin/Debug/net7.0/*.dll ~/arcade-backup/'

echo "== Copying source"
git ls-files -z | rsync -a --from0 --files-from=- ./ "$PI":pigames/

echo "== Copying program files"
rsync -a "$OUT"/*.dll "$OUT"/*.pdb "$OUT"/*.json "$PI":pigames/All/bin/Debug/net7.0/

echo "== Restarting the arcade"
ssh "$PI" 'systemctl --user restart arcade; sleep 8; systemctl --user is-active arcade; vcgencmd get_throttled'
echo "Done."
