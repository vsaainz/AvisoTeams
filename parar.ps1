# Cierra Aviso Teams (solo el de esta carpeta)
$strPrograma = Join-Path $PSScriptRoot 'app\AvisoTeams.exe'
Get-Process -Name AvisoTeams -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $strPrograma } | Stop-Process -Force
Write-Output 'Aviso Teams parado.'
