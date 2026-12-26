#!/usr/bin/env sh
# Refreshes lib/MatUi from a release tag of MatDesign: scripts/update-matui.sh <folder of MatDesign> matui-v0.22.0
set -eu
cd "$(dirname "$0")/.."
git -C "$1" rev-parse --verify --quiet "refs/tags/$2" > /dev/null || { echo "There is no tag $2 in $1." >&2; exit 1; }
rm -rf lib/MatUi
git -C "$1" archive "$2" src/MatUi | tar -x -C lib --strip-components=1
sed -i "s/tag matui-v[0-9.]*/tag $2/; s|<MatUiVersion>.*</MatUiVersion>|<MatUiVersion>${2#matui-v}</MatUiVersion>|" Directory.Build.props README.md CLAUDE.md
