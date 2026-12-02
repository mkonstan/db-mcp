<#
.SYNOPSIS
Builds dbmcp-<version>.mcpb, the Claude Desktop extension: the self-contained server plus manifest.json, zipped.

.DESCRIPTION
An .mcpb is a zip with manifest.json at its root. This script:
  1. publishes DbMcp.Server into a fresh staging folder (never src\publish, and it stops no running
     server: Claude Desktop and Claude Code may be using an installed copy);
  2. removes every published appsettings*.json (a developer's copy can hold real connection strings) and
     the register/unregister scripts (Claude Desktop does the registering), then adds mcpb\appsettings.json,
     the clean one written for the package: logging settings and an empty Connections section. The user's
     connections come from the file picked in the extension's settings (--connections), merged by alias;
  2b. refuses to pack if that file ever gains a connection;
  3. stamps manifest.json with the server's version (MinVer, from the git tag);
  4. zips the staging folder into the output folder.

.PARAMETER OutDir
Where the .mcpb goes. Default: artifacts\ next to this script (git-ignored).
#>
param([string]$OutDir = (Join-Path $PSScriptRoot 'artifacts'))

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$stage = Join-Path ([IO.Path]::GetTempPath()) ('dbmcp-mcpb-' + [guid]::NewGuid().ToString('N'))
$server = Join-Path $stage 'server'
try {
    dotnet publish (Join-Path $PSScriptRoot 'DbMcp.Server\DbMcp.Server.csproj') -c Release -o $server --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    Get-ChildItem $server -File | Where-Object { $_.Name -like 'appsettings*.json' -or $_.Name -like '*register.bat' } |
        Remove-Item

    $packageSettings = Join-Path $PSScriptRoot 'mcpb\appsettings.json'
    $shipped = Get-Content $packageSettings -Raw | ConvertFrom-Json
    if ($shipped.PSObject.Properties['Connections'] -and @($shipped.Connections.PSObject.Properties).Count -gt 0) {
        throw "mcpb\appsettings.json must ship with an empty Connections section; connections go in the user's picked file."
    }
    Copy-Item $packageSettings (Join-Path $server 'appsettings.json')

    $exe = Join-Path $server 'DbMcp.Server.exe'
    if (-not (Test-Path $exe)) { throw "The publish produced no $exe." }
    $version = ((Get-Item $exe).VersionInfo.ProductVersion -split '\+')[0]

    # Replace the one placeholder rather than re-serialize: the manifest keeps its own layout.
    $template = Get-Content (Join-Path $PSScriptRoot 'mcpb\manifest.json') -Raw
    $placeholder = '"version": "0.0.0"'
    if (([regex]::Matches($template, [regex]::Escape($placeholder))).Count -ne 1) {
        throw "mcpb\manifest.json must hold exactly one $placeholder placeholder."
    }
    Set-Content (Join-Path $stage 'manifest.json') ($template.Replace($placeholder, "`"version`": `"$version`"")) -NoNewline

    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $package = Join-Path $OutDir "dbmcp-$version.mcpb"
    if (Test-Path $package) { Remove-Item $package }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $package)
    Write-Output $package
}
finally {
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
}
