param(
    [string]$OutputExe = (Join-Path $PSScriptRoot 'ReplyShade.exe'),
    [string]$CheckSource,
    [string]$CheckClass
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319'
$winMetadata = Join-Path $env:windir 'System32/WinMetadata'
$winRuntime = Join-Path $env:windir 'Microsoft.NET/assembly/GAC_MSIL/System.Runtime.WindowsRuntime/v4.0_4.0.0.0__b77a5c561934e089/System.Runtime.WindowsRuntime.dll'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler) -or !(Test-Path -LiteralPath $winRuntime) -or !(Test-Path -LiteralPath $winMetadata)) {
    throw 'A 64-bit Windows installation with .NET Framework and Windows Runtime metadata is required.'
}

$sourceDirectory = Join-Path $PSScriptRoot 'src'
$sources = Get-ChildItem -LiteralPath $sourceDirectory -File -Filter '*.cs' | Select-Object -ExpandProperty FullName
$references = @(
    'System.Drawing.dll'
    'System.Windows.Forms.dll'
    'System.Net.Http.dll'
    'System.Security.dll'
    'System.Web.Extensions.dll'
    (Join-Path $framework 'System.Runtime.dll')
    $winRuntime
)
foreach ($name in 'Foundation', 'Globalization', 'Graphics', 'Media', 'Storage') {
    $references += Join-Path $winMetadata "Windows.$name.winmd"
}

$manifest = Join-Path $sourceDirectory 'App.manifest'
$targetType = if ($CheckSource) { 'exe' } else { 'winexe' }
$arguments = @('/nologo', "/target:$targetType", '/platform:x64', '/optimize+', '/langversion:5', '/codepage:65001',
    "/win32manifest:$manifest", "/out:$OutputExe")
if ($CheckSource) {
    if (!$CheckClass) { throw '-CheckClass is required with -CheckSource.' }
    $arguments += "/main:$CheckClass"
    $sources += (Resolve-Path -LiteralPath $CheckSource).Path
}
$arguments += $references | ForEach-Object { "/r:$_" }
$arguments += $sources

& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
