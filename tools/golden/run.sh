#!/usr/bin/env bash
# ゴールデンデータを作り直す。
#   PG=/path/to/battle_break/power-grid tools/golden/run.sh
# three.js 版（仕様の正解）でボットを動かし、操作と日ごとの状態を
# dotnet/GridCity.Sim.Tests/Golden/*.json.gz に書き出す。
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="$here/../../dotnet/GridCity.Sim.Tests/Golden"
PG="${PG:?PG に battle_break/power-grid のパスを指定してください}"
tmp="$PG/golden-tmp"
mkdir -p "$tmp" "$out"
cp "$here"/*.ts "$tmp/"
cd "$PG"
run() { # name script seed days
  OUT="$tmp/$1.json" JUMP_DAY="${JUMP_DAY:-}" npx vite-node "golden-tmp/$2" "$3" "$4" -new -mesh > "$tmp/$1.log" || { cat "$tmp/$1.log"; exit 1; }
  gzip -9 -c "$tmp/$1.json" > "$out/$1.json.gz"
  echo "$1: $(tail -1 "$tmp/$1.log" | cut -c1-120)"
}
run story-s1 story-record.ts 1 45
run story-s12345 story-record.ts 12345 60
JUMP_DAY=12 run story-s7-jump story-record.ts 7 45
run endless-s3 endless-record.ts 3 40
run endless-s5 endless-record.ts 5 40
rm -rf "$tmp"
