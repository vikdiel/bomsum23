#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
root=$PWD
version=$(awk '/^m_EditorVersion:/ {print $2}' ProjectSettings/ProjectVersion.txt)
dotnet="/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet"
if [[ ! -x "$dotnet" ]]; then dotnet=dotnet; fi
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
cat > "$tmp/GpxChecks.csproj" <<'PROJECT'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
</Project>
PROJECT
cp "$root/Assets/StoryCycling/Runtime/WorldGen/GpxImport.cs" "$root/Assets/StoryCycling/Runtime/WorldGen/RouteLibrary.cs" "$root/scripts/ci/GpxImportChecks.cs" "$tmp/"
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$dotnet" run --project "$tmp/GpxChecks.csproj"
