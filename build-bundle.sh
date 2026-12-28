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
#   ./build-bundle.sh [repo-path] [--deploy] [--deploy-server]
#     repo-path        HEVSuitAssets checkout (default: ../HEVSuitAssets next to this script)
#     --deploy         also copy the bundle into the SPT plugin directory
#     --deploy-server  build + copy the server mod (DLL + db/) into the SPT server's
#                      user/mods/HEVSuitMod; independent of the Unity bundle build
#
# Environment overrides:
#   UNITY_EDITOR   explicit editor binary path (skips auto-detection)
#   SPT_DIR        SPT install root used by --deploy / --deploy-server
#                  (default: /mnt/Secondary/Games/SPT5, the SPT 5.0 install)
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$SCRIPT_DIR/../HEVSuitAssets"
DEPLOY=0
DEPLOY_SERVER=0
for arg in "$@"; do
	case "$arg" in
		--deploy) DEPLOY=1 ;;
		--deploy-server) DEPLOY_SERVER=1 ;;
		-*) echo "error: unknown option '$arg'" >&2; exit 2 ;;
		*) REPO="$arg" ;;
	esac
done

# Build the server mod and copy DLL + db/ into the SPT server's mods folder.
deploy_server_mod() {
	SPT="${SPT_DIR:-/mnt/Secondary/Games/SPT5}"
	MODS="$SPT/SPT_Runtime/user/mods/HEVSuitMod"
	echo "building server mod..."
	# Build against the same install we deploy into: the server csproj resolves its
	# SPTarkov and WTT-ServerCommonLib references from there.
	dotnet build "$SCRIPT_DIR/Server/HEVSuitMod.Server.csproj" -c Release \
		-p:SptDir="$SPT" \
		-p:WttServerLibDir="$SPT/SPT_Runtime/user/mods/WTT-ServerCommonLib/"
	DLL="$SCRIPT_DIR/Server/bin/Release/net10.0/com.Landonk89.hevsuitmod.server.dll"
	if [[ ! -f "$DLL" ]]; then
		echo "error: server build output not found at '$DLL'" >&2
		exit 1
	fi
	mkdir -p "$MODS"
	cp "$DLL" "$MODS/"
	rm -rf "$MODS/db"
	cp -r "$SCRIPT_DIR/Server/db" "$MODS/"
	echo "deployed server mod to $MODS (DLL + db/)"
}

# --deploy-server alone needs no Unity project, so handle it before the
# bundle-build prerequisites; with --deploy as well, run it after the bundle.
if [[ $DEPLOY_SERVER -eq 1 && $DEPLOY -eq 0 ]]; then
	deploy_server_mod
	exit 0
fi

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
	SPT="${SPT_DIR:-/mnt/Secondary/Games/SPT5}"
	DEST="$SPT/BepInEx/plugins/HEVSuitMod"
	if [[ -d "$SPT/BepInEx/plugins" ]]; then
		mkdir -p "$DEST"
		cp "$BUNDLE" "$DEST/"
		echo "deployed to $DEST/"
	else
		echo "warning: --deploy given but '$SPT/BepInEx/plugins' does not exist; bundle left in place" >&2
	fi
fi

if [[ $DEPLOY_SERVER -eq 1 ]]; then
	deploy_server_mod
fi