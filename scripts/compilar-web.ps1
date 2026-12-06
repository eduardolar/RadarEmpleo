# Compila la web (Angular) y la deja en src/RadarEmpleo.Api/wwwroot, de donde la sirve la API: en el PC en
# http://localhost:5180 y en el movil por Tailscale (F12). Hay que correrlo despues de cada "git pull". Funciona en
# Windows PowerShell 5.1 y en PowerShell 7. Solo ASCII.
#
#   .\scripts\compilar-web.ps1
#
# Sale con 0 si la deja copiada y con 1 si falta npm o falla npm ci, ng build o la copia; entonces wwwroot se queda
# como estaba. Si la API estaba arrancada sin wwwroot, hay que reiniciarla para que sirva la web.
$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$web = Join-Path $raiz 'web'
$salida = Join-Path $web 'dist/radar-web/browser'
$destino = Join-Path $raiz 'src/RadarEmpleo.Api/wwwroot'
# La nueva se copia aparte y se cambia al final: si algo falla, wwwroot no se queda a medias.
$nuevo = "$destino.nuevo"
$viejo = "$destino.viejo"

if (-not (Get-Command npm -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('No se encuentra npm: instala Node (mira el README). La web no se ha tocado.')
    exit 1
}

# Un node_modules que es un enlace (junction) a otra carpeta: npm ci la vaciaria.
$modulos = Join-Path $web 'node_modules'
if ((Test-Path -LiteralPath $modulos) -and
    ((Get-Item -LiteralPath $modulos -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    [Console]::Error.WriteLine("web/node_modules es un enlace a otra carpeta: npm ci la vaciaria. Quita el enlace y vuelve a lanzarlo. La web no se ha tocado.")
    exit 1
}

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

# Restos de una vez que fallo a medias.
foreach ($resto in @($nuevo, $viejo)) {
    if (Test-Path -LiteralPath $resto) {
        Remove-Item -LiteralPath $resto -Recurse -Force
    }
}
Copy-Item -LiteralPath $salida -Destination $nuevo -Recurse

# El cambio: la de antes pasa a wwwroot.viejo y la nueva a wwwroot. Si falla el segundo paso, vuelve la de antes.
$habia = Test-Path -LiteralPath $destino
if ($habia) {
    Rename-Item -LiteralPath $destino -NewName (Split-Path -Leaf $viejo)
}
try {
    Rename-Item -LiteralPath $nuevo -NewName (Split-Path -Leaf $destino)
}
catch {
    if ($habia) {
        Rename-Item -LiteralPath $viejo -NewName (Split-Path -Leaf $destino)
    }
    [Console]::Error.WriteLine("No se ha podido poner la web nueva: $($_.Exception.Message) La de antes sigue en wwwroot.")
    exit 1
}
# La de antes, fuera: sus archivos con hash ya no los pide nadie.
if ($habia) {
    Remove-Item -LiteralPath $viejo -Recurse -Force
}
Write-Output "Web compilada en $destino."
exit 0
