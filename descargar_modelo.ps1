# Descarga el modelo de voz en español de Vosk (38 MB) en la carpeta "modelo".
# Solo hace falta la primera vez; después la app funciona sin internet.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # sin la barra de progreso, PowerShell 5 descarga mucho más rápido
$strNombre  = 'vosk-model-small-es-0.42'
$strDestino = Join-Path $PSScriptRoot 'modelo'
if (Test-Path (Join-Path $strDestino 'am\final.mdl')) { Write-Output 'El modelo de voz ya está descargado.'; exit 0 }

$strTemporal = Join-Path ([IO.Path]::GetTempPath()) ('avisoteams_' + [guid]::NewGuid())
New-Item -ItemType Directory $strTemporal | Out-Null
try {
    Write-Output "Descargando $strNombre..."
    $strZip = Join-Path $strTemporal 'modelo.zip'
    Invoke-WebRequest "https://alphacephei.com/vosk/models/$strNombre.zip" -OutFile $strZip -UseBasicParsing
    Expand-Archive $strZip -DestinationPath $strTemporal
    # El zip trae una carpeta dentro: se copia su contenido a "modelo"
    New-Item -ItemType Directory $strDestino -Force | Out-Null
    Copy-Item (Join-Path $strTemporal "$strNombre\*") $strDestino -Recurse -Force
    Write-Output 'Modelo de voz listo.'
}
finally { Remove-Item $strTemporal -Recurse -Force }
