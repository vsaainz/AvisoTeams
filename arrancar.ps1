# Arranca Aviso Teams. Si ya está en marcha, solo enseña su ventana.
$strPrograma = Join-Path $PSScriptRoot 'app\AvisoTeams.exe'
if (-not (Test-Path $strPrograma)) {
    Write-Output 'Primera vez: preparando el modelo de voz y compilando...'
    & (Join-Path $PSScriptRoot 'descargar_modelo.ps1')
    dotnet publish (Join-Path $PSScriptRoot 'AvisoTeams.csproj') -c Release -o (Join-Path $PSScriptRoot 'app') --nologo -v q
    if ($LASTEXITCODE -ne 0) { exit 1 }
}
Start-Process $strPrograma -WorkingDirectory (Join-Path $PSScriptRoot 'app')
Write-Output 'Aviso Teams en marcha (icono amarillo junto al reloj).'
