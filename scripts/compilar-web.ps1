# Compila la web (Angular) y la deja en src/RadarEmpleo.Api/wwwroot, de donde la sirve la API: en el PC en
# http://localhost:5180 y en el movil por Tailscale (F12). Hay que correrlo despues de cada "git pull". Funciona en
# Windows PowerShell 5.1 y en PowerShell 7. Solo ASCII.
#
#   .\scripts\compilar-web.ps1
#
# Sale con 0 si la deja copiada y con 1 si falla npm ci o ng build; entonces wwwroot se queda como estaba. Si la API
# estaba arrancada sin wwwroot, hay que reiniciarla para que sirva la web.
$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$web = Join-Path $raiz 'web'
$salida = Join-Path $web 'dist/radar-web/browser'
$destino = Join-Path $raiz 'src/RadarEmpleo.Api/wwwroot'

Push-Location -LiteralPath $web
try {
    # Con 'Continue': en 5.1, con 'Stop', lo que npm escribe en stderr pararia el script antes de mirar su codigo.
    $ErrorActionPreference = 'Continue'
    & npm ci --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) {
        [Console]::Error.WriteLine('npm ci ha fallado: la web no se ha tocado.')
        exit 1
    }
    & npx ng build
    if ($LASTEXITCODE -ne 0) {
        [Console]::Error.WriteLine('ng build ha fallado: la web no se ha tocado.')
        exit 1
    }
    $ErrorActionPreference = 'Stop'
}
finally {
    Pop-Location
}

# Sin el worker, el movil no se enteraria de las versiones nuevas: mejor no copiar.
if (-not (Test-Path -LiteralPath (Join-Path $salida 'ngsw-worker.js'))) {
    [Console]::Error.WriteLine('El build no trae ngsw-worker.js: la web no se ha tocado.')
    exit 1
}

# La de antes, fuera: sus archivos con hash ya no los pide nadie.
if (Test-Path -LiteralPath $destino) {
    Remove-Item -LiteralPath $destino -Recurse -Force
}
Copy-Item -LiteralPath $salida -Destination $destino -Recurse
Write-Output "Web compilada en $destino."
exit 0
