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
