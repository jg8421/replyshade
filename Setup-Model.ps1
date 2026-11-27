param([switch]$Compact)

$ErrorActionPreference = 'Stop'
if ($Compact) {
    $repository = 'Qwen2.5-0.5B-Instruct-GGUF'
    $name = 'qwen2.5-0.5b-instruct-q4_k_m.gguf'
    $size = 491400032
    $hash = '74A4DA8C9FDBCD15BD1F6D01D621410D31C6FC00986F5EB687824E7B93D7A9DB'
} else {
    $repository = 'Qwen2.5-1.5B-Instruct-GGUF'
    $name = 'qwen2.5-1.5b-instruct-q4_k_m.gguf'
    $size = 1117320736
    $hash = '6A1A2EB6D15622BF3C96857206351BA97E1AF16C30D7A74EE38970E434E9407E'
}

$modelDirectory = Join-Path $PSScriptRoot 'model'
New-Item -ItemType Directory -Path $modelDirectory -Force | Out-Null
$final = Join-Path $modelDirectory $name
$partial = "$final.part"

function Test-Model([string]$Path) {
    return (Test-Path -LiteralPath $Path -PathType Leaf) -and
        ((Get-Item -LiteralPath $Path).Length -eq $size) -and
        ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $hash)
}

if (Test-Path -LiteralPath $final) {
    if (!(Test-Model $final)) { throw "An existing model failed validation. Move it out of the model folder before retrying: $name" }
    Write-Output "Model ready: $name"
    return
}

if (!(Test-Model $partial)) {
    if ((Test-Path -LiteralPath $partial) -and (Get-Item -LiteralPath $partial).Length -ge $size) {
        throw "An existing partial file failed validation. Move it aside before trying a fresh download: $name.part"
    }
    $curl = Get-Command curl.exe -ErrorAction Stop
    $url = "https://huggingface.co/Qwen/$repository/resolve/main/${name}?download=true"
    Write-Output "Downloading $name ($size bytes). Rerun this script to resume an interrupted download."
    & $curl.Source --fail --location --retry 2 --connect-timeout 20 --continue-at - --output $partial $url
    if ($LASTEXITCODE -ne 0) { throw "Download stopped ($LASTEXITCODE). The partial file was kept for resuming." }
}

if (!(Test-Model $partial)) { throw "Model checksum or file size mismatch: $name.part" }
Move-Item -LiteralPath $partial -Destination $final
Write-Output "Model ready: $name"
