using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="BloqueoEjecucion"/>: formato del archivo <c>.en-curso</c> y cuándo está caducado.</summary>
public class BloqueoEjecucionTests
{
    private static readonly DateTime Ahora = new(2026, 11, 16, 8, 0, 0, DateTimeKind.Utc);

    private static BloqueoLeido Bloqueo(DateTime caduca, int? pid = 4321, DateTime? inicio = null) =>
        new(1, BloqueoEjecucion.QuienTareaLunes, "Rastreo", null, pid, inicio ?? Ahora.AddMinutes(-10), caduca, true);

    [Fact]
    public void Serializar_DaLaLineaDelPlan()
    {
        var b = BloqueoEjecucion.DeLaApp(TareaAgente.AnalizarEncaje, 12, 4321, Ahora, TimeSpan.FromMinutes(5));
        Assert.Equal(
            """{"version":1,"quien":"RadarEmpleo","tarea":"AnalizarEncaje","ejecucionId":12,"pid":4321,"inicioUtc":"2026-11-16T08:00:00Z","caducaUtc":"2026-11-16T08:10:00Z","usaChrome":false}""",
            BloqueoEjecucion.Serializar(b));
    }

    [Fact]
    public void Leer_LoQueEscribeLaApp_DaLoMismo()
    {
        var b = BloqueoEjecucion.DeLaApp(TareaAgente.ExtraerRegistro, 3, 99, Ahora, TimeSpan.FromMinutes(10));
        Assert.Equal(b, BloqueoEjecucion.Leer(BloqueoEjecucion.Serializar(b)));
    }

    [Fact]
    public void Leer_LoQueEscribePowerShell_LoEntiende()
    {
        // ConvertTo-Json -Compress de la tarea de los lunes: fechas con «o» y sin ejecucionId.
        var b = BloqueoEjecucion.Leer("""
            {"version":1,"quien":"TareaLunes","tarea":"Rastreo","pid":5555,"inicioUtc":"2026-11-16T07:00:00.1234567Z","caducaUtc":"2026-11-16T07:45:00.1234567Z","usaChrome":true}
            """);

        Assert.NotNull(b);
        Assert.Equal("TareaLunes", b.Quien);
        Assert.Equal(5555, b.Pid);
        Assert.Null(b.EjecucionId);
        Assert.True(b.UsaChrome);
        Assert.Equal(DateTimeKind.Utc, b.CaducaUtc.Kind);
        Assert.Equal(new DateTime(2026, 11, 16, 7, 45, 0, DateTimeKind.Utc), b.CaducaUtc.AddTicks(-1234567));
    }

    /// <summary>
    /// La línea tal cual la dejó <c>_rastreo_semanal.ps1</c> con Windows PowerShell 5.1 (prueba de la F7c, 29/11/2026):
    /// <c>@{…} | ConvertTo-Json -Compress</c> ordena las claves a su manera, y las fechas van con «o» (7 decimales y «Z»).
    /// </summary>
    private const string LineaDePowerShell =
        """{"inicioUtc":"2026-11-29T17:20:22.7072657Z","version":1,"caducaUtc":"2026-11-29T18:05:22.7112744Z","pid":25364,"tarea":"Rastreo","quien":"TareaLunes","usaChrome":true}""";

    [Fact]
    public void Leer_LaLineaExactaDeLaTareaDeLosLunes_LaEntiendeEntera()
    {
        var inicio = new DateTime(2026, 11, 29, 17, 20, 22, DateTimeKind.Utc).AddTicks(7072657);
        var caduca = new DateTime(2026, 11, 29, 18, 5, 22, DateTimeKind.Utc).AddTicks(7112744);

        var b = BloqueoEjecucion.Leer(LineaDePowerShell);

        Assert.Equal(new BloqueoLeido(1, BloqueoEjecucion.QuienTareaLunes, "Rastreo", null, 25364, inicio, caduca, true), b);
        // Las fechas son UTC de verdad: ni se quedan sin tipo ni se pasan a la hora de Madrid (una hora más).
        Assert.Equal(DateTimeKind.Utc, b!.InicioUtc!.Value.Kind);
        Assert.Equal(DateTimeKind.Utc, b.CaducaUtc.Kind);
        Assert.Equal("la tarea de los lunes", BloqueoEjecucion.NombreVisible(b.Quien));
    }

    [Fact]
    public void EstaCaducado_ConLaLineaDeLaTareaDeLosLunes_SusCuarentaYCincoMinutosYSuProceso()
    {
        var b = BloqueoEjecucion.Leer(LineaDePowerShell)!;
        var modificado = b.InicioUtc!.Value;
        // PowerShell arrancó antes de escribir el bloqueo.
        DateTime? Vivo(int pid) => pid == 25364 ? modificado.AddSeconds(-1) : null;

        // Un minuto antes de caducar sigue ocupado; un minuto después, no.
        Assert.False(BloqueoEjecucion.EstaCaducado(b, modificado, b.CaducaUtc.AddMinutes(-1), Vivo));
        Assert.True(BloqueoEjecucion.EstaCaducado(b, modificado, b.CaducaUtc.AddMinutes(1), Vivo));
        // Si han matado la tarea, se da por libre al momento.
        Assert.True(BloqueoEjecucion.EstaCaducado(b, modificado, modificado.AddMinutes(1), _ => null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no es json")]
    [InlineData("[1,2]")]
    [InlineData("""{"quien":"TareaLunes"}""")]
    [InlineData("""{"caducaUtc":"2026-11-16T07:45:00Z"}""")]
    [InlineData("""{"quien":"TareaLunes","caducaUtc":"mañana"}""")]
    public void Leer_Ilegible_DaNull(string texto)
    {
        Assert.Null(BloqueoEjecucion.Leer(texto));
    }

    /// <summary>Recién modificado: así solo cuenta lo que se prueba.</summary>
    private static readonly DateTime Modificado = Ahora.AddMinutes(-1);

    [Fact]
    public void EstaCaducado_PorFecha()
    {
        Assert.True(BloqueoEjecucion.EstaCaducado(Bloqueo(Ahora.AddSeconds(-1)), Modificado, Ahora, _ => Ahora.AddHours(-1)));
    }

    [Fact]
    public void EstaCaducado_ConElProcesoVivoYEnFecha_No()
    {
        Assert.False(BloqueoEjecucion.EstaCaducado(Bloqueo(Ahora.AddMinutes(30)), Modificado, Ahora, _ => Ahora.AddHours(-1)));
    }

    [Fact]
    public void EstaCaducado_PorPidMuerto()
    {
        Assert.True(BloqueoEjecucion.EstaCaducado(Bloqueo(Ahora.AddMinutes(30)), Modificado, Ahora, _ => null));
    }

    [Fact]
    public void EstaCaducado_PorPidConOtraHoraDeInicio()
    {
        // El proceso con ese pid empezó después que el bloqueo: es otro.
        Assert.True(BloqueoEjecucion.EstaCaducado(Bloqueo(Ahora.AddMinutes(30)), Modificado, Ahora, _ => Ahora.AddMinutes(-1)));
    }

    [Fact]
    public void EstaCaducado_SinPidYRecien_No()
    {
        Assert.False(BloqueoEjecucion.EstaCaducado(Bloqueo(Ahora.AddMinutes(30), pid: null), Modificado, Ahora, _ => null));
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(61, true)]
    public void EstaCaducado_UnaCaducidadMuyLejanaTieneTopeDeUnaHoraDesdeLaModificacion(int minutos, bool caducado)
    {
        var lejano = Bloqueo(Ahora.AddDays(30));
        Assert.Equal(caducado, BloqueoEjecucion.EstaCaducado(lejano, Ahora.AddMinutes(-minutos), Ahora, _ => Ahora.AddHours(-2)));
    }

    [Fact]
    public void EstaCaducado_SinPid_NoEsEterno()
    {
        var sinPid = Bloqueo(Ahora.AddDays(30), pid: null);
        Assert.True(BloqueoEjecucion.EstaCaducado(sinPid, Ahora.AddMinutes(-61), Ahora, _ => null));
    }

    [Fact]
    public void EstaCaducado_PidSinHoraLegible_NoEsEterno()
    {
        // InicioDelProceso da MinValue cuando el proceso existe pero no deja leer su hora: vivo, pero solo una hora.
        var b = Bloqueo(Ahora.AddDays(30));
        Assert.False(BloqueoEjecucion.EstaCaducado(b, Ahora.AddMinutes(-30), Ahora, _ => DateTime.MinValue));
        Assert.True(BloqueoEjecucion.EstaCaducado(b, Ahora.AddMinutes(-61), Ahora, _ => DateTime.MinValue));
    }

    [Fact]
    public void EstaCaducado_UnaModificacionFuturaCuentaComoCaducado()
    {
        // Si contara como «ahora», volvería a contar como ahora en cada sondeo y sería eterno.
        var b = Bloqueo(Ahora.AddDays(30));
        Assert.True(BloqueoEjecucion.EstaCaducado(b, Ahora.AddYears(5), Ahora, _ => Ahora.AddHours(-2)));
        Assert.True(BloqueoEjecucion.EstaCaducado(b, Ahora.AddMinutes(10), Ahora, _ => Ahora.AddHours(-2)));
        // Un adelanto pequeño del reloj se admite.
        Assert.False(BloqueoEjecucion.EstaCaducado(b, Ahora.AddSeconds(30), Ahora, _ => Ahora.AddHours(-2)));
    }

    /// <summary>
    /// El bloqueo de guardar el perfil (F14) no es de ninguna ejecución: visto desde la ejecución 12 de la misma API NO
    /// cuenta como caducado mientras no pase su minuto (la regla del pid propio es para lo que dejó una ejecución ya
    /// terminada). Con el archivo abierto: <c>EscritorPerfilTests.Guardar_MientrasEscribe_UnaEjecucionDeLaMismaApiNoLeQuitaElBloqueo</c>.
    /// </summary>
    [Fact]
    public void EstaCaducado_ElDeGuardarPerfilVistoDesdeUnaEjecucionDeLaMismaApi_NoHastaQuePaseSuMinuto()
    {
        var guardando = BloqueoEjecucion.DeGuardarPerfil(4321, Ahora);

        Assert.Equal(new BloqueoLeido(1, "RadarEmpleo", "GuardarPerfil", null, 4321, Ahora, Ahora.AddMinutes(1), false), guardando);
        Assert.Equal(guardando, BloqueoEjecucion.Leer(BloqueoEjecucion.Serializar(guardando)));
        Assert.False(BloqueoEjecucion.EstaCaducado(guardando, Ahora, Ahora, _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: 12));
        Assert.False(BloqueoEjecucion.EstaCaducado(guardando, Ahora, Ahora.AddSeconds(59), _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: 12));
        Assert.True(BloqueoEjecucion.EstaCaducado(guardando, Ahora, Ahora.AddSeconds(61), _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: 12));
        // Si la API que lo puso ya no existe, sí (lo dejó al cerrarse a medias).
        Assert.True(BloqueoEjecucion.EstaCaducado(guardando, Ahora, Ahora, _ => null, pidPropio: 9999, ejecucionActual: 12));
        // Uno de una ejecución (no de guardar el perfil) sigue contando como caducado para otra ejecución de la misma API.
        Assert.True(BloqueoEjecucion.EstaCaducado(guardando with { Tarea = "AnalizarEncaje", EjecucionId = 7 }, Ahora, Ahora,
            _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: 12));
        // Desde otro guardado (sin ejecución) y desde otro proceso, tampoco.
        Assert.False(BloqueoEjecucion.EstaCaducado(guardando, Ahora, Ahora, _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: null));
        Assert.False(BloqueoEjecucion.EstaCaducado(guardando, Ahora, Ahora, _ => Ahora.AddHours(-1), pidPropio: 9999, ejecucionActual: 12));
        // Y nunca dura más de un minuto.
        Assert.True(BloqueoEjecucion.EstaCaducado(guardando, Ahora, Ahora.AddSeconds(61), _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: null));
    }

    [Fact]
    public void EstaCaducado_UnoPropioDeOtraEjecucion_Si()
    {
        var propio = new BloqueoLeido(1, BloqueoEjecucion.QuienRadar, "AnalizarEncaje", 7, 4321, Ahora.AddMinutes(-1), Ahora.AddMinutes(9), false);

        Assert.True(BloqueoEjecucion.EstaCaducado(propio, Modificado, Ahora, _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: 8));
        Assert.False(BloqueoEjecucion.EstaCaducado(propio, Modificado, Ahora, _ => Ahora.AddHours(-1), pidPropio: 4321, ejecucionActual: 7));
        // De otra API viva (otro pid): no.
        Assert.False(BloqueoEjecucion.EstaCaducado(propio, Modificado, Ahora, _ => Ahora.AddHours(-1), pidPropio: 9999, ejecucionActual: 8));
    }

    /// <summary>
    /// Al revés que el de arriba: el guardado del perfil (sin ejecución) ve el bloqueo de una ejecución de su misma API.
    /// Si esa ejecución aún lo tiene abierto (una preparación de la F8 en marcha), está ocupado hasta su fecha o hasta que
    /// muera su proceso; si ya lo soltó y el archivo se quedó porque no se pudo borrar, está caducado.
    /// </summary>
    [Fact]
    public void EstaCaducado_UnaEjecucionDeLaMismaApiVistaDesdeElGuardadoDelPerfil_SoloSiYaNoLoTieneAbierto()
    {
        var preparando = BloqueoEjecucion.DeLaApp(TareaAgente.Redactar, 1, 4321, Ahora, TimeSpan.FromMinutes(30));

        // Viva: la ejecución 1 lo tiene abierto.
        Assert.False(BloqueoEjecucion.EstaCaducado(preparando, Ahora, Ahora, _ => Ahora.AddHours(-1),
            pidPropio: 4321, ejecucionActual: null, ejecucionesConBloqueo: [1]));
        // Su fecha y su proceso la caducan igual.
        Assert.True(BloqueoEjecucion.EstaCaducado(preparando, Ahora, preparando.CaducaUtc.AddSeconds(1), _ => Ahora.AddHours(-1),
            pidPropio: 4321, ejecucionActual: null, ejecucionesConBloqueo: [1]));
        Assert.True(BloqueoEjecucion.EstaCaducado(preparando, Ahora, Ahora, _ => null,
            pidPropio: 4321, ejecucionActual: null, ejecucionesConBloqueo: [1]));
        // Terminada (ya no lo tiene nadie, u otra ejecución distinta): el archivo que quedó está caducado.
        Assert.True(BloqueoEjecucion.EstaCaducado(preparando, Ahora, Ahora, _ => Ahora.AddHours(-1),
            pidPropio: 4321, ejecucionActual: null, ejecucionesConBloqueo: []));
        Assert.True(BloqueoEjecucion.EstaCaducado(preparando, Ahora, Ahora, _ => Ahora.AddHours(-1),
            pidPropio: 4321, ejecucionActual: null, ejecucionesConBloqueo: [2]));
        // Sin la lista (al arrancar, con el mismo pid), la regla del pid propio sigue como antes.
        Assert.True(BloqueoEjecucion.EstaCaducado(preparando, Ahora, Ahora, _ => Ahora.AddHours(-1),
            pidPropio: 4321, ejecucionActual: null));
        // De otra API viva (otro pid), la lista no cuenta: ocupado.
        Assert.False(BloqueoEjecucion.EstaCaducado(preparando, Ahora, Ahora, _ => Ahora.AddHours(-1),
            pidPropio: 9999, ejecucionActual: null, ejecucionesConBloqueo: []));
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(61, true)]
    public void IlegibleCaducado_SesentaMinutosDespuesDeModificarlo(int minutos, bool caducado)
    {
        Assert.Equal(caducado, BloqueoEjecucion.IlegibleCaducado(Ahora.AddMinutes(-minutos), Ahora));
    }

    [Fact]
    public void IlegibleCaducado_ConFechaFutura_CuentaComoCaducado()
    {
        Assert.True(BloqueoEjecucion.IlegibleCaducado(Ahora.AddYears(1), Ahora));
        Assert.False(BloqueoEjecucion.IlegibleCaducado(Ahora.AddSeconds(30), Ahora));
    }

    [Theory]
    [InlineData("TareaLunes", "la tarea de los lunes")]
    [InlineData("Empleo", "tu sesión de /empleo en Claude Code")]
    [InlineData("RadarEmpleo", "otra ventana de RadarEmpleo")]
    [InlineData(null, "otro programa")]
    [InlineData("", "otro programa")]
    [InlineData("Otro", "otro programa")]
    [InlineData("empleo", "otro programa")]
    [InlineData("<script>alert(1)</script>", "otro programa")]
    [InlineData("C:\\Users\\alguien\\secreto.txt", "otro programa")]
    public void NombreVisible_SoloNombraALosConocidos(string? quien, string visible)
    {
        Assert.Equal(visible, BloqueoEjecucion.NombreVisible(quien));
    }

    [Theory]
    [InlineData(null, "(vacío)")]
    [InlineData("Otro", "Otro")]
    [InlineData("<script>alert(1)</script>", "scriptalert1/script")]
    [InlineData("\u0007\u202E", "(vacío)")]
    [InlineData("una tarea con un nombre larguísimo que no cabe en la pantalla", "una tarea con un nombre larguísimo que n")]
    public void NombreSaneado_ParaElLog(string? texto, string saneado)
    {
        Assert.Equal(saneado, BloqueoEjecucion.NombreSaneado(texto));
    }
}
