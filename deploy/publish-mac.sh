#!/bin/bash
# Builds the website for IIS on a Mac (or Linux) and packs it as kreis-site.zip for copying to the server.
# The package is the same as deploy/publish.ps1 makes on Windows.
set -e
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
dotnet test KreisAdmission.sln -c Release
rm -rf publish kreis-site.zip
dotnet publish src/KreisAdmission.Web/KreisAdmission.Web.csproj -c Release -o publish
(cd publish && zip -qr ../kreis-site.zip .)
echo "Done: $root/kreis-site.zip. Copy it to the server (see deploy/INSTALL-IIS.md, section 7)."
