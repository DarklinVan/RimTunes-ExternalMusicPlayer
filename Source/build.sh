#!/usr/bin/env bash
# Builds "RimTunes - External Player":
#   .tools/out/RimTunes.ExternalPlayer.dll   -> 1.7/Assemblies/RimTunes.ExternalPlayer.dll
#   .tools/out/RimTunesExternalPlayer.exe    -> 1.7/ExternalPlayer/RimTunesExternalPlayer.exe
#
# Compiled with the Roslyn compiler from the .NET SDK, no Visual Studio or NuGet needed.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
: "${RIMWORLD_PATH:=D:/SteamLibrary/steamapps/common/RimWorld}"
: "${HARMONY_PATH:=D:/SteamLibrary/steamapps/workshop/content/294100/2009463077/1.7/Assemblies/0Harmony.dll}"
: "${WINMD_PATH:=C:/Program Files (x86)/Windows Kits/10/UnionMetadata/10.0.26100.0/Windows.winmd}"
: "${REFASM:=C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2}"
: "${NETREF:=C:/Program Files/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.15/ref/net10.0}"
: "${DEPLOY_DIR:=$RIMWORLD_PATH/Mods/RimTunesExternalMusicPlayer}"

DOTNET="$(command -v dotnet || echo "/c/Program Files/dotnet/dotnet.exe")"
SDK=""
for dir in "/c/Program Files/dotnet/sdk"/10.*; do
  [ -d "$dir" ] && SDK="$dir"
done
if [ -z "$SDK" ]; then echo "No .NET 10 SDK found." >&2; exit 1; fi
CSC="$SDK/Roslyn/bincore/csc.dll"
WINRUNTIME="C:/Windows/Microsoft.NET/Framework64/v4.0.30319/System.Runtime.WindowsRuntime.dll"

export DOTNET_CLI_HOME="$ROOT/.tools/home"
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_NOLOGO=1
export DOTNET_CLI_TELEMETRY_OPTOUT=1
mkdir -p "$DOTNET_CLI_HOME"

OUT="$ROOT/.tools/out"
mkdir -p "$OUT"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

win() { cygpath -w "$1"; }

echo "== Building helper (Windows SMTC bridge, .NET Framework 4.7.2)"
{
  echo "/nologo"
  echo "/target:exe"
  echo "/platform:anycpu"
  echo "/optimize+"
  echo "/deterministic"
  echo "/langversion:7.3"
  echo "/out:\"$(win "$OUT/RimTunesExternalPlayer.exe")\""
  for f in mscorlib System System.Core; do echo "/r:\"$REFASM/$f.dll\""; done
  echo "/r:\"$REFASM/Facades/System.Runtime.dll\""
  echo "/r:\"$WINMD_PATH\""
  echo "/r:\"$WINRUNTIME\""
  echo "\"$(win "$ROOT/Source/Helper/Program.cs")\""
} > "$tmp/helper.rsp"
"$DOTNET" "$(win "$CSC")" "@$(win "$tmp/helper.rsp")"

echo "== Building in-game assembly (net10.0, game assemblies)"
{
  echo "/nologo"
  echo "/target:library"
  echo "/platform:anycpu"
  echo "/optimize+"
  echo "/deterministic"
  echo "/langversion:7.3"
  echo "/nostdlib+"
  echo "/out:\"$(win "$OUT/RimTunes.ExternalPlayer.dll")\""
  for f in "$NETREF"/*.dll; do echo "/r:\"$(win "$f")\""; done
  echo "/r:\"$(win "$RIMWORLD_PATH/Assembly-CSharp.dll")\""
  echo "/r:\"$(win "$RIMWORLD_PATH/UnityStubs.dll")\""
  echo "/r:\"$(win "$HARMONY_PATH")\""
  for f in "$ROOT/Source/SMTC"/*.cs; do echo "\"$(win "$f")\""; done
} > "$tmp/mod.rsp"
"$DOTNET" "$(win "$CSC")" "@$(win "$tmp/mod.rsp")"

echo "== Installing build output into the mod folder"
mkdir -p "$ROOT/1.7/Assemblies" "$ROOT/1.7/ExternalPlayer"
cp -f "$OUT/RimTunes.ExternalPlayer.dll" "$ROOT/1.7/Assemblies/RimTunes.ExternalPlayer.dll"
cp -f "$OUT/RimTunesExternalPlayer.exe" "$ROOT/1.7/ExternalPlayer/RimTunesExternalPlayer.exe"

echo "== Done"
ls -la "$OUT/RimTunes.ExternalPlayer.dll" "$OUT/RimTunesExternalPlayer.exe"

# ---------------------------------------------------------------------------
# Deploy the whole mod into the game's Mods folder so no manual copying is needed.
# Set SKIP_DEPLOY=1 to only build, or DEPLOY_DIR=... to target another location.
# ---------------------------------------------------------------------------
if [ "${SKIP_DEPLOY:-0}" != "1" ]; then
  echo "== Deploying to $DEPLOY_DIR"
  if mkdir -p "$DEPLOY_DIR" 2>/dev/null; then
    cp -r "$ROOT/About" "$ROOT/Languages" "$ROOT/Screenshots" "$ROOT/1.7" "$ROOT/README.md" "$ROOT/LICENSE" "$DEPLOY_DIR/" && echo "   deployed to $DEPLOY_DIR"
  else
    echo "   WARNING: cannot write $DEPLOY_DIR (access denied); skipping deploy." >&2
  fi
fi