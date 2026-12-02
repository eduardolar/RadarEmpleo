# Pasa un .docx a PDF con un Word oculto y NUEVO. Va embebido en RadarEmpleo.Services y ConversorPdfWord lo lanza sin
# escribirlo en el disco: powershell.exe -NoProfile -NonInteractive -EncodedCommand <este texto>, con las rutas en las
# variables de entorno RADAR_PDF_DOCX y RADAR_PDF_PDF del proceso (nunca como codigo).
#
# Escribe en la salida, cada cosa en una linea JSON:
#   {"pidWord":1234,"inicioWord":638...}  el WINWORD.EXE que ha creado (pid y hora de inicio en ticks UTC), en cuanto lo
#                                         sabe: si el script se cuelga, C# mata ESE proceso y ningun otro
#   {"aviso":"..."}                       no ha podido saber cual es su Word (si se cuelga, nadie lo cerrara)
#   {"paginasWord":1,"paginasPdf":1}      al acabar bien (codigo 0)
#   {"error":"..."}                       si falla (codigo 1)
#
# Nunca toca un Word que no sea el suyo: no cierra documentos ajenos, y solo hace Quit() de la instancia que ha creado
# y que sigue sin mas documentos. Solo ASCII.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
$Docx = $env:RADAR_PDF_DOCX
$Pdf = $env:RADAR_PDF_PDF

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

# De los procesos con ese nombre que no estaban antes, el que ha arrancado COM para nosotros: lleva -Embedding en su
# linea de ordenes (el que abre Eduardo a mano, no). Solo vale si es exactamente uno; si no, $null.
function Get-WordPropio($antes, [string]$nombre = 'WINWORD') {
    $nuevos = @(Get-Process -Name $nombre -ErrorAction SilentlyContinue | Where-Object { $antes -notcontains $_.Id })
    if ($nuevos.Count -eq 0) { return $null }
    $lineas = @(Get-CimInstance Win32_Process -Filter "Name='$nombre.EXE'" -OperationTimeoutSec 10)
    $propios = @($nuevos | Where-Object {
        $id = $_.Id
        @($lineas | Where-Object { $_.ProcessId -eq $id -and $_.CommandLine -match '[-/]Embedding' }).Count -eq 1
    })
    if ($propios.Count -ne 1) { return $null }
    $propios[0]
}

$word = $null
$documento = $null
$proceso = $null
$esNuestra = $false
$seguridadAntes = $null
$codigo = 1
try {
    if ([string]::IsNullOrEmpty($Docx) -or [string]::IsNullOrEmpty($Pdf)) { throw 'Faltan RADAR_PDF_DOCX o RADAR_PDF_PDF.' }
    if (-not (Test-Path -LiteralPath $Docx -PathType Leaf)) { throw 'No existe el .docx.' }
    if (Test-Path -LiteralPath $Pdf) { throw 'El PDF ya existe: no se pisa.' }

    $antes = @(Get-Process -Name WINWORD -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $word = New-Object -ComObject Word.Application
    # Una instancia recien creada no se ve y no tiene documentos. Si no es asi, es de Eduardo: no se toca.
    if ($word.Visible -or $word.Documents.Count -ne 0) { throw 'Word ha devuelto una instancia que ya estaba en uso: no se toca.' }
    $esNuestra = $true
    $word.Visible = $false
    $word.DisplayAlerts = 0          # wdAlertsNone
    $seguridadAntes = $word.AutomationSecurity
    $word.AutomationSecurity = 3     # msoAutomationSecurityForceDisable: sin macros

    try { $proceso = Get-WordPropio $antes } catch { $proceso = $null }
    if ($null -ne $proceso) {
        # El manejador abierto: mientras viva este script, ese pid no puede pasar a otro proceso.
        $null = $proceso.Handle
        Write-LineaJson ([ordered]@{ pidWord = $proceso.Id; inicioWord = $proceso.StartTime.ToUniversalTime().Ticks })
    }
    else {
        Write-LineaJson ([ordered]@{ aviso = 'No se ha podido saber cual es el WINWORD.EXE creado: si la conversion se cuelga, no se cerrara.' })
    }

    # Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert,
    #      WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible, OpenAndRepair, DocumentDirection,
    #      NoEncodingDialog): solo lectura, sin conversion, sin recientes y sin dialogo de codificacion. Las claves de
    # relleno hacen que un documento protegido falle en vez de pedir la clave en un dialogo.
    $clave = 'sin-clave'
    $documento = $word.Documents.Open([ref]$Docx, [ref]$false, [ref]$true, [ref]$false, [ref]$clave, [ref]$clave, [ref]$false,
        [ref]$clave, [ref]$clave, [ref]0, [ref]65001, [ref]$true, [ref]$false, [ref]0, [ref]$true)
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
                # Eduardo ha abierto un documento mientras tanto y Windows lo ha metido en esta instancia: se deja
                # abierta, como una normal (avisos y macros como estaban), y se le ensena.
                try { $word.DisplayAlerts = -1 } catch { }
                try { if ($null -ne $seguridadAntes) { $word.AutomationSecurity = $seguridadAntes } } catch { }
                try { $word.Visible = $true } catch { }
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
