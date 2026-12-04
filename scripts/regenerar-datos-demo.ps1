# Genera los datos de la demo (F13) en una carpeta nueva y les pasa el comprobador de datos personales. Funciona en
# Windows PowerShell 5.1 y en PowerShell 7 (ubuntu).
#
#   .\scripts\regenerar-datos-demo.ps1 C:\ruta\salida
#
# Llama a la consola tools/RadarEmpleo.Demo ("generar --salida <carpeta>"), que usa el mismo PreparadorCarpetaDemo y el
# mismo SembradorDemo que la API en modo Demo y deja en <carpeta> el Curriculum de la demo y radar-demo.db. Despues pasa
# scripts/comprobar-datos-personales.ps1 en modo "carpeta" sobre la salida. La salida tiene que ser una carpeta nueva o
# vacia y fuera del repositorio: nunca se escribe en datos-ejemplo ni en la BD real.
#
# Sale con 0 si la genera y el comprobador no encuentra nada, 1 si encuentra algo y 2 si algo esta mal (o con lo que diga
# la consola si no ha podido generarla). Solo ASCII.
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Salida
)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$comprobador = Join-Path $PSScriptRoot 'comprobar-datos-personales.ps1'
if (-not (Test-Path -LiteralPath $comprobador)) {
    [Console]::Error.WriteLine('Falta scripts/comprobar-datos-personales.ps1: no se ha generado nada.')
    exit 2
}

# Con un array: asi "--" y la ruta llegan tal cual a dotnet tambien en Windows PowerShell 5.1.
$argumentos = @('run', '--project', (Join-Path $raiz 'tools/RadarEmpleo.Demo'), '--', 'generar', '--salida', $Salida)
& dotnet @argumentos
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $comprobador carpeta $Salida
exit $LASTEXITCODE
