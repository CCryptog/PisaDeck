param([string]$Tag = "", [string]$Source = "")
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot -Parent)
$version = ([xml](Get-Content -Raw PisaDeck/PisaDeck.csproj)).Project.PropertyGroup.Version
if ($Tag -and $Tag -ne "v$version") { throw "Tag $Tag does not match v$version" }

function Invoke-DotnetBuild {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed: $args" }
}
$extra = @()
if ($Source) { $extra = @('--source', $Source, '-p:NuGetAudit=false') }
$out = "dist/v$version"
$work = ".build/release-$([Guid]::NewGuid().ToString('N'))"
if (-not (Test-Path vendor/PisaDeck-SDK/Plugin.Abstractions/IPlugin.cs)) {
    throw 'SDK missing. Run git submodule update --init --recursive before building.'
}
New-Item -ItemType Directory -Force -Path $out,$work | Out-Null
Invoke-DotnetBuild build Tests -c Release -r win-x64 '-m:1' '-p:UseSharedCompilation=false' @extra
& ".\Tests\bin\Release\net10.0-windows\win-x64\Tests.exe"
if ($LASTEXITCODE -ne 0) { throw 'Fixture checks failed' }
Invoke-DotnetBuild build vendor/PisaDeck-SDK/Starter -c Release '-m:1' '-p:UseSharedCompilation=false' @extra
Invoke-DotnetBuild publish PisaDeck -c Release -r win-x64 --self-contained true '-m:1' '-p:UseSharedCompilation=false' '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' '-p:DebugType=None' -o "$work/app" @extra

$setup = "$out/PisaDeck-Setup-v$version-win-x64.exe"
Copy-Item -LiteralPath "$work/app/PisaDeck.exe" -Destination $setup -Force
$plugin = "vendor/PisaDeck-SDK/Starter/bin/Release/net10.0"
$trace = & $setup --plugin-debug (Resolve-Path $plugin).Path 0 | Out-String
if ($trace -notmatch 'Deck EX1_144') { throw "Plugin integration failed: $trace" }
Get-FileHash -LiteralPath $setup -Algorithm SHA256 |
    ForEach-Object { "$($_.Hash.ToLowerInvariant())  $(Split-Path $_.Path -Leaf)" } |
    Set-Content -Encoding ascii -Path "$out/SHA256SUMS.txt"
Get-ChildItem -LiteralPath $out
