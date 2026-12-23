#!/bin/sh
# Needs Mono's mcs. Usage: ./build.sh <game's Managed folder> <PPModLoader/core folder>
set -e
M="$1"; C="$2"; mkdir -p out
set --; for f in "$M"/*.dll; do set -- "$@" "-r:$f"; done
F="-target:library -optimize+ -noconfig -nostdlib -langversion:latest"
mcs $F -out:out/PPModLoader.Start.dll "$@" "-r:$C/Mono.Cecil.dll" start/*.cs
mcs $F -out:out/PPModLoader.dll "$@" "-r:$C/0Harmony.dll" "-r:$C/Mono.Cecil.dll" src/*.cs
mcs $F -out:out/Multiplayer.dll "$@" -r:out/PPModLoader.dll plugins/multiplayer/*.cs
mcs $F -out:out/PP3D.dll "$@" "-r:$C/0Harmony.dll" -r:out/PPModLoader.dll plugins/pp3d/*.cs
mcs $F -out:out/Handheld.dll "$@" "-r:$C/0Harmony.dll" -r:out/PPModLoader.dll plugins/handheld/*.cs
