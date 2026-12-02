# Pasa un .docx a PDF con un Word oculto y NUEVO. Lo lanza ConversorPdfWord (va embebido en RadarEmpleo.Services):
#   powershell.exe -NoProfile -NonInteractive -File convertir-pdf.ps1 -Docx <ruta.docx> -Pdf <ruta.pdf>
#
# Escribe en la salida, cada cosa en una linea JSON:
#   {"pidWord":1234,"inicioWord":638...}    el WINWORD.EXE que ha creado (pid y hora de inicio en ticks UTC), en cuanto
#                                           lo sabe: si el script se cuelga, C# mata ESE proceso y ningun otro
#   {"paginasWord":1,"paginasPdf":1}        al acabar bien (codigo 0)
#   {"error":"..."}                         si falla (codigo 1)
#
# Nunca toca un Word que no sea el suyo: no cierra documentos ajenos, y solo hace Quit() de la instancia que ha creado
# y que sigue sin mas documentos. Solo ASCII: Windows PowerShell 5.1 lee los .ps1 sin BOM como ANSI.
param(
    [Parameter(Mandatory = $true)][string]$Docx,
    [Parameter(Mandatory = $true)][string]$Pdf
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }

function Write-LineaJson($datos) {
    [Console]::Out.WriteLine(($datos | ConvertTo-Json -Compress))
    [Console]::Out.Flush()
}

function Clear-ObjetoCom($objeto) {
    if ($null -ne $objeto) {
        try { [void][System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($objeto) } catch { }
    }
}

# Las paginas del PDF, contadas por Windows (Windows.Data.Pdf), no por Word.
function Get-PaginasPdf([string]$ruta) {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
    $null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType = WindowsRuntime]
    $comoTarea = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    } | Select-Object -First 1
    $esperar = {
        param($operacion, [Type]$tipo)
        $tarea = $comoTarea.MakeGenericMethod($tipo).Invoke($null, @($operacion))
        [void]$tarea.Wait(60000)
        if (-not $tarea.IsCompleted) { throw 'Windows no ha terminado de leer el PDF.' }
        $tarea.Result
    }
    $archivo = & $esperar ([Windows.Storage.StorageFile]::GetFileFromPathAsync($ruta)) ([Windows.Storage.StorageFile])
    $documento = & $esperar ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($archivo)) ([Windows.Data.Pdf.PdfDocument])
    [int]$documento.PageCount
}

$word = $null
$documento = $null
$proceso = $null
$esNuestra = $false
$codigo = 1
try {
    if (-not (Test-Path -LiteralPath $Docx -PathType Leaf)) { throw 'No existe el .docx.' }
    if (Test-Path -LiteralPath $Pdf) { throw 'El PDF ya existe: no se pisa.' }

    # Los Word que ya habia: el unico nuevo tras crear la aplicacion es el nuestro.
    $antes = @(Get-Process -Name WINWORD -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $word = New-Object -ComObject Word.Application
    # Una instancia recien creada no se ve y no tiene documentos. Si no es asi, es de Eduardo: no se toca.
    if ($word.Visible -or $word.Documents.Count -ne 0) { throw 'Word ha devuelto una instancia que ya estaba en uso: no se toca.' }
    $esNuestra = $true
    $word.Visible = $false
    $word.DisplayAlerts = 0          # wdAlertsNone
    $word.AutomationSecurity = 3     # msoAutomationSecurityForceDisable: sin macros

    $nuevos = @(Get-Process -Name WINWORD -ErrorAction SilentlyContinue | Where-Object { $antes -notcontains $_.Id })
    if ($nuevos.Count -eq 1) {
        # Con mas de uno (alguien ha abierto Word a la vez) no se sabe cual es: no se anuncia ninguno.
        $proceso = $nuevos[0]
        Write-LineaJson ([ordered]@{ pidWord = $proceso.Id; inicioWord = $proceso.StartTime.ToUniversalTime().Ticks })
    }

    # Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument): solo lectura, sin conversion y
    # sin recientes. La clave de relleno hace que un documento protegido falle en vez de pedirla en un dialogo.
    $documento = $word.Documents.Open([ref]$Docx, [ref]$false, [ref]$true, [ref]$false, [ref]'sin-clave')
    $paginasWord = [int]$documento.ComputeStatistics(2)   # wdStatisticPages
    $documento.ExportAsFixedFormat($Pdf, 17, $false)      # wdExportFormatPDF, sin abrirlo despues
    $documento.Close([ref]0)                              # wdDoNotSaveChanges
    Clear-ObjetoCom $documento
    $documento = $null

    if (-not (Test-Path -LiteralPath $Pdf -PathType Leaf)) { throw 'Word no ha dejado el PDF.' }
    $paginasPdf = Get-PaginasPdf $Pdf
    Write-LineaJson ([ordered]@{ paginasWord = $paginasWord; paginasPdf = $paginasPdf })
    $codigo = 0
}
catch {
    Write-LineaJson ([ordered]@{ error = [string]$_.Exception.Message })
}
finally {
    if ($null -ne $documento) {
        try { $documento.Close([ref]0) } catch { }
        Clear-ObjetoCom $documento
    }
    if ($null -ne $word) {
        $cerrada = $false
        if ($esNuestra) {
            $quedan = 1
            try { $quedan = $word.Documents.Count } catch { }
            if ($quedan -eq 0) {
                try { $word.Quit([ref]0); $cerrada = $true } catch { }
            }
            else {
                # Eduardo ha abierto un documento mientras tanto y Windows lo ha metido en esta instancia: se le ensena
                # y se deja abierta.
                try { $word.DisplayAlerts = -1; $word.Visible = $true } catch { }
            }
        }
        Clear-ObjetoCom $word
        [GC]::Collect()
        [GC]::WaitForPendingFinalizers()
        # Si tras Quit() el proceso no se va, se mata: es el mismo objeto de proceso que se identifico al crearlo.
        if ($cerrada -and $null -ne $proceso) {
            try { if (-not $proceso.WaitForExit(10000)) { $proceso.Kill() } } catch { }
        }
    }
}
exit $codigo
