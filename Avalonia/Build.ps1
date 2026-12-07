param(
    [string]$LazarusDir = 'C:\lazarus',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin\publish')
)

$ErrorActionPreference = 'Stop'
$source = Split-Path $PSScriptRoot -Parent
& (Join-Path $source 'Build.ps1') -LazarusDir $LazarusDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$config = Join-Path $source '.build\lazarus-config'
& (Join-Path $LazarusDir 'lazbuild.exe') --quiet "--lazarusdir=$LazarusDir" "--pcp=$config" (Join-Path $PSScriptRoot 'ReportBridge.lpi')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$project = Join-Path $PSScriptRoot 'ChequeWorkbench.Avalonia.csproj'
$publish = [IO.Path]::GetFullPath($OutputDirectory)
dotnet publish $project -c Release -r win-x64 --self-contained -o $publish `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:AssemblyName=ChequeWorkbench-Avalonia-win-x64 -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Copy-Item -LiteralPath (Join-Path $source 'LICENSE') -Destination $publish
Copy-Item -LiteralPath (Join-Path $source 'licenses') -Destination $publish -Recurse -Force
