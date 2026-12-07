param(
    [string]$LazarusDir = 'C:\lazarus'
)

$ErrorActionPreference = 'Stop'
$upstream = Join-Path $LazarusDir 'components\ideintf'
$localInspector = Join-Path $PSScriptRoot '.build\inspector'
$source = [IO.File]::ReadAllText((Join-Path $upstream 'objectinspector.pp'))
$drawCall = 'CurRow.Editor.PropDrawName(Canvas, NameTextRect, DrawState);'
if ([regex]::Matches($source, [regex]::Escape($drawCall)).Count -ne 1) {
    throw 'Lazarus Object Inspector source differs from the supported 4.8 layout.'
}

# Keep the change in the drawing code so property editors and serialized names
# continue to use the original RTTI metadata.
$source = [regex]::Replace($source, '(?m)^implementation\r?$', "implementation`n`nuses ReportPropertyNames;")
$source = $source.Replace($drawCall, @'
if not DrawReportPropertyName(Canvas, NameTextRect, CurRow.Editor.GetName) then
      CurRow.Editor.PropDrawName(Canvas, NameTextRect, DrawState);
'@)

$null = New-Item -ItemType Directory -Force -Path (Join-Path $localInspector 'images')
Copy-Item -LiteralPath (Join-Path $upstream 'objectinspector.lfm') -Destination $localInspector
Copy-Item -LiteralPath (Join-Path $upstream 'images\ideintf_images.res') -Destination (Join-Path $localInspector 'images')
[IO.File]::WriteAllText((Join-Path $localInspector 'objectinspector.pp'), $source, [Text.UTF8Encoding]::new($false))

$settings = Join-Path $PSScriptRoot '.build\lazarus-config'
& (Join-Path $LazarusDir 'lazbuild.exe') --quiet "--lazarusdir=$LazarusDir" "--pcp=$settings" (Join-Path $PSScriptRoot 'ChequeWorkbench.lpi')
exit $LASTEXITCODE
