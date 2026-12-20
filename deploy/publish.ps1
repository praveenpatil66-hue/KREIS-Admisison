# Builds the website for IIS into .\publish
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
dotnet test "$root\KreisAdmission.sln" -c Release
dotnet publish "$root\src\KreisAdmission.Web\KreisAdmission.Web.csproj" -c Release -o "$root\publish"
Write-Host "Done. Copy $root\publish to the server (see deploy\INSTALL-IIS.md)."
