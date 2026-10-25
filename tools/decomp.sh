#!/usr/bin/env bash
# Decompile individual game types for analysis into reference/types/ (git-ignored).
# Usage: tools/decomp.sh Full.Type.Name [...]
set -u
out=/home/rogerw/projects/Battletech/reference/types
cd /mnt/c || exit 1
for t in "$@"; do
  /mnt/c/Temp/bt_tools/ilspycmd.exe -t "$t" -r 'C:\Temp\bt_managed' 'C:\Temp\bt_managed\Assembly-CSharp.dll' 2>&1 | tr -d '\r' > "$out/$t.cs"
  echo "$t: $(wc -l < "$out/$t.cs") lines"
done
