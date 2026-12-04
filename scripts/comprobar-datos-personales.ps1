# Busca datos personales en el repositorio con tools/ComprobarDatosPersonales (F13). Funciona en Windows PowerShell 5.1
# y en PowerShell 7 (ubuntu). La lista privada nunca va en el repositorio: en la variable DATOS_PERSONALES_PRIVADOS (una
# entrada por linea) o en un archivo con -Privados.
#
#   .\scripts\comprobar-datos-personales.ps1                       el arbol (git ls-files)
#   .\scripts\comprobar-datos-personales.ps1 carpeta C:\ruta\salida una carpeta (incluida la .db)
#   .\scripts\comprobar-datos-personales.ps1 historial -Privados C:\ruta\lista.txt
#
# Sale con 0 si no encuentra nada (historial: siempre 0, solo informa), 1 si encuentra algo y 2 si algo esta mal.
# Solo ASCII.
param(
    [Parameter(Position = 0)][ValidateSet('arbol', 'carpeta', 'historial')][string]$Modo = 'arbol',
    [Parameter(Position = 1)][string]$Ruta,
    [string]$Privados
)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$proyecto = Join-Path $raiz 'tools/ComprobarDatosPersonales'
# Un 1 es "ha encontrado algo": todo lo que no deja revisar (rutas, compilacion) sale con 2.
try {
    $argumentos = @('run', '--no-build', '--project', $proyecto, '--', $Modo)
    if ($Modo -eq 'carpeta') {
        if (-not $Ruta) { throw 'Falta la carpeta: comprobar-datos-personales.ps1 carpeta <ruta>' }
        $argumentos += (Resolve-Path -LiteralPath $Ruta).Path
    }
    $argumentos += @('--repo', $raiz)
    if ($Privados) { $argumentos += @('--privados', (Resolve-Path -LiteralPath $Privados).Path) }
}
catch {
    [Console]::Error.WriteLine("No se puede revisar: $($_.Exception.Message)")
    exit 2
}
& dotnet build $proyecto --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { [Console]::Error.WriteLine('No compila el comprobador: no se ha revisado nada.'); exit 2 }
& dotnet @argumentos
exit $LASTEXITCODE
