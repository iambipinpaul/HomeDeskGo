#Requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -Raw -LiteralPath (Join-Path $repositoryRoot 'third-party/freerdp-client.json') | ConvertFrom-Json
$downloadDirectory = Join-Path $repositoryRoot '.tools/freerdp'
$archivePath = Join-Path $downloadDirectory 'client.zip'
$extractDirectory = Join-Path $downloadDirectory 'client'
$outputDirectory = Join-Path $repositoryRoot 'src/UI/HomeDeskGo.UI.Web/wwwroot/vendor/freerdp'
New-Item -ItemType Directory -Force -Path $downloadDirectory | Out-Null

if (!(Test-Path -LiteralPath $archivePath) -or
    (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash -ne $manifest.sha256) {
    Write-Host "Downloading pinned FreeRDP client: $($manifest.release)"
    Invoke-WebRequest -Uri $manifest.url -OutFile $archivePath
}

if ((Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash -ne $manifest.sha256) {
    throw 'FreeRDP archive checksum does not match third-party/freerdp-client.json.'
}

Expand-Archive -LiteralPath $archivePath -DestinationPath $extractDirectory -Force
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
foreach ($assetName in @('sdl-freerdp.js', 'sdl-freerdp.wasm', 'MANIFEST')) {
    Copy-Item -LiteralPath (Join-Path $extractDirectory $assetName) -Destination $outputDirectory -Force
}

# The pinned client embeds its microphone processor in the JS bundle. Serve the
# same processor as a file so AudioWorklet can load it under script-src 'self'.
$client = Get-Content -Raw -LiteralPath (Join-Path $extractDirectory 'sdl-freerdp.js')
$processor = [regex]::Match($client, 'function\(\)\{class FreeRDPAudinCapture extends AudioWorkletProcessor.*?registerProcessor\("freerdp-audin-capture",FreeRDPAudinCapture\)\}')
if (!$processor.Success) {
    throw 'The pinned FreeRDP microphone processor has changed. Check the worklet before updating the client.'
}
Set-Content -LiteralPath (Join-Path $outputDirectory 'audin-worklet.js') -Value "// HomeDesk Go extracted and wrapped this FreeRDP processor. See licenses/freerdp/LICENSE.`n($($processor.Value))();" -Encoding utf8NoBOM

Copy-Item -LiteralPath (Join-Path $extractDirectory 'licenses') -Destination $outputDirectory -Recurse -Force
Write-Host "FreeRDP client ready in $outputDirectory"
