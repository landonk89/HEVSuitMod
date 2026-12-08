#!/usr/bin/env bash
# Build hevsuit.bundle from the HEVSuitAssets Unity project, headless.
#
# Uses Unity's batch mode (-batchmode -quit -executeMethod): the editor binary
# runs with no window and exits when done. It must be installed via Unity Hub
# under ~/Unity/Hub/Editor/<version>/Editor/Unity; the project pins its version
# in ProjectSettings/ProjectVersion.txt. A newer patch of the same LTS line is
# accepted as a fallback, with a warning.
#
# Usage:
#   ./build-bundle.sh [repo-path] [--deploy]
#     repo-path   HEVSuitAssets checkout (default: ../HEVSuitAssets next to this script)
#     --deploy    also copy the bundle into the SPT plugin directory
#
# Environment overrides:
#   UNITY_EDITOR   explicit editor binary path (skips auto-detection)
#   SPT_DIR        SPT install root used by --deploy (default: /mnt/Secondary/Games/spt)
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$SCRIPT_DIR/../HEVSuitAssets"
DEPLOY=0
for arg in "$@"; do
	case "$arg" in
		--deploy) DEPLOY=1 ;;
		-*) echo "error: unknown option '$arg'" >&2; exit 2 ;;
		*) REPO="$arg" ;;
	esac
done

if [[ ! -d "$REPO" ]]; then
	echo "error: HEVSuitAssets repo not found at '$REPO' (pass its path as the first argument)" >&2
	exit 1
fi
REPO="$(cd "$REPO" && pwd)"

PINNED="$(sed -n 's/^m_EditorVersion: //p' "$REPO/ProjectSettings/ProjectVersion.txt")"
if [[ -z "$PINNED" ]]; then
	echo "error: could not read pinned Unity version from '$REPO/ProjectSettings/ProjectVersion.txt'" >&2
	exit 1
fi

# Editor resolution order: UNITY_EDITOR override, the pinned version, then any
# installed editor of the same major.minor (LTS) line, newest patch first.
EDITOR_BIN="${UNITY_EDITOR:-}"
if [[ -z "$EDITOR_BIN" ]]; then
	HUB_DIR="$HOME/Unity/Hub/Editor"
	if [[ -x "$HUB_DIR/$PINNED/Editor/Unity" ]]; then
		EDITOR_BIN="$HUB_DIR/$PINNED/Editor/Unity"
	else
		LTS_PREFIX="${PINNED%.*}" # 2022.3.32f1 -> 2022.3
		FALLBACK="$(find "$HUB_DIR" -maxdepth 1 -name "$LTS_PREFIX.*" -type d 2>/dev/null | sort -V | tail -1 || true)"
		if [[ -n "$FALLBACK" && -x "$FALLBACK/Editor/Unity" ]]; then
			echo "warning: pinned Unity $PINNED not installed; falling back to $(basename "$FALLBACK") (same LTS line)" >&2
			EDITOR_BIN="$FALLBACK/Editor/Unity"
		fi
	fi
fi

if [[ -z "$EDITOR_BIN" ]]; then
	cat >&2 <<EOF
error: no usable Unity editor found.
Install the pinned version ($PINNED) via Unity Hub (Installs -> Install editor -> Archive),
or set UNITY_EDITOR to the path of an editor binary.
Looked for: $HOME/Unity/Hub/Editor/$PINNED/Editor/Unity
EOF
	exit 1
fi

echo "repo:   $REPO"
echo "editor: $EDITOR_BIN"
LOG="$(mktemp /tmp/hevsuit-bundle-build-XXXXXX.log)"
echo "log:    $LOG"

set +e
"$EDITOR_BIN" -batchmode -quit \
	-projectPath "$REPO" \
	-executeMethod CreateAssetBundles.BuildAllAssetBundles \
	-logFile "$LOG"
RC=$?
set -e

BUNDLE="$REPO/Assets/AssetBundles/hevsuit.bundle"
if [[ $RC -ne 0 || ! -f "$BUNDLE" ]]; then
	echo "error: bundle build failed (exit $RC). Last log lines:" >&2
	tail -40 "$LOG" >&2
	echo >&2
	echo "hint: batch mode needs an activated Unity license; open Unity Hub once and sign in." >&2
	exit 1
fi

echo "built:  $BUNDLE ($(du -h "$BUNDLE" | cut -f1))"

if [[ $DEPLOY -eq 1 ]]; then
	SPT="${SPT_DIR:-/mnt/Secondary/Games/spt}"
	DEST="$SPT/BepInEx/plugins/HEVSuitMod"
	if [[ -d "$DEST" ]]; then
		cp "$BUNDLE" "$DEST/"
		echo "deployed to $DEST/"
	else
		echo "warning: --deploy given but '$DEST' does not exist; bundle left in place" >&2
	fi
fi