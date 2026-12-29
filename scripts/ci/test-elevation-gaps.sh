#!/usr/bin/env bash
# ANF-26: prüft GeoElevation.FillGaps (GPX-Höhenlücken) mit dotnet, ohne Unity-Lauf.
set -euo pipefail
cd "$(dirname "$0")/../.."
root=$PWD
version=$(awk '/^m_EditorVersion:/ {print $2}' ProjectSettings/ProjectVersion.txt)
dotnet="/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet"
if [[ ! -x "$dotnet" ]]; then dotnet=dotnet; fi
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
cat > "$tmp/EleChecks.csproj" <<'PROJECT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType><LangVersion>9</LangVersion></PropertyGroup>
</Project>
PROJECT
cp "$root/Assets/StoryCycling/Runtime/WorldGen/GeoPoint.cs" "$root/scripts/ci/ElevationGapChecks.cs" "$tmp/"
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$dotnet" run --project "$tmp/EleChecks.csproj"
