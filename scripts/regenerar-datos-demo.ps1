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
# Sale con 0 si la genera y el comprobador no encuentra nada, 1 si encuentra algo (o un PDF que no es el CV de ejemplo) y
# 2 si algo esta mal o la consola no ha podido generarla. Solo ASCII.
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

# Con un array: asi "--" y la ruta llegan tal cual a dotnet tambien en Windows PowerShell 5.1. Con 'Continue': en 5.1, con
# 'Stop', lo que la consola escribe en stderr pararia el script antes de mirar su codigo de salida.
$ErrorActionPreference = 'Continue'
$argumentos = @('run', '--project', (Join-Path $raiz 'tools/RadarEmpleo.Demo'), '--', 'generar', '--salida', $Salida)
& dotnet @argumentos
if ($LASTEXITCODE -ne 0) {
    [Console]::Error.WriteLine('No se ha podido generar la demo: no se ha comprobado nada.')
    exit 2
}
$ErrorActionPreference = 'Stop'

# La excepcion de permitidos.json solo vale para el CV inventado de datos-ejemplo: todos los PDF de la salida tienen que
# ser copias exactas suyas.
$cv = Join-Path $raiz 'datos-ejemplo/Candidaturas/Semana 2026-11-02 (2 - 8 nov)/CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf'
$hashCv = (Get-FileHash -LiteralPath $cv -Algorithm SHA256).Hash
$distintos = @(Get-ChildItem -LiteralPath $Salida -Recurse -File -Filter '*.pdf' |
    Where-Object { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash -ne $hashCv })
if ($distintos.Count -gt 0) {
    $distintos | ForEach-Object { [Console]::Error.WriteLine("PDF que no es el CV de ejemplo: $($_.FullName)") }
    exit 1
}

& $comprobador carpeta $Salida
exit $LASTEXITCODE
