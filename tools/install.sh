#!/usr/bin/env bash
# Build the mod and copy it into the BattleTech mods folder (Documents\My Games\BattleTech\mods).
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
win_proj=$(wslpath -w "$root/src/CoopSkirmish/CoopSkirmish.csproj")
docs=$(cd /mnt/c && powershell.exe -NoProfile -Command '[Environment]::GetFolderPath("MyDocuments")' | tr -d '\r')
dest="$docs\\My Games\\BattleTech\\mods\\CoopSkirmish"
cd /mnt/c
"/mnt/c/Program Files/dotnet/dotnet.exe" build "$win_proj" -c Release -o 'C:\Temp\bt_coop_build' | grep -E "error|Build succeeded" | sort -u
powershell.exe -NoProfile -Command "New-Item -ItemType Directory -Force -Path '$dest' | Out-Null; Copy-Item -Force 'C:\\Temp\\bt_coop_build\\CoopSkirmish.dll','C:\\Temp\\bt_coop_build\\mod.json' -Destination '$dest'; if (Test-Path '$dest\\data') { Remove-Item -Recurse -Force '$dest\\data' }; Copy-Item -Recurse -Force 'C:\\Temp\\bt_coop_build\\data' -Destination '$dest\\data'"
echo "Installed to $dest"

# The Clan pack (spec/17): data only. It loads only if the player has installed the
# community asset bundle "CAB-Clan Mech" in the same mods folder.
clan_src=$(wslpath -w "$root/src/CoopClan")
clan_dest="$docs\\My Games\\BattleTech\\mods\\CoopSkirmishClan"
powershell.exe -NoProfile -Command "if (Test-Path '$clan_dest') { Remove-Item -Recurse -Force '$clan_dest' }; Copy-Item -Recurse -Force '$clan_src' -Destination '$clan_dest'"
echo "Installed the Clan pack to $clan_dest"
if powershell.exe -NoProfile -Command "exit [int](-not (Test-Path '$docs\\My Games\\BattleTech\\mods\\CAB-Clan Mech\\mod.json'))"; then
  echo "CAB-Clan Mech found: Clan 'Mechs will load."
else
  echo "CAB-Clan Mech is not installed, so the Clan pack will stay off (see README)."
fi
