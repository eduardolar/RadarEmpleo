using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>Monta lo que los agentes necesitan de la configuración y comprueba que tiene sentido al arrancar.</summary>
public static class ConfiguracionAgentes
{
    /// <summary>Las opciones del ejecutor a partir de las de la API (Services no referencia a Api).</summary>
    public static OpcionesEjecutor Opciones(OpcionesAgentes agentes, OpcionesRadar radar)
    {
        var carpetaDatos = string.IsNullOrWhiteSpace(agentes.CarpetaDatos)
            ? Path.GetDirectoryName(radar.RutaBaseDatosEfectiva())!
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(agentes.CarpetaDatos));
        ExigirModeloValido(agentes);
        return new OpcionesEjecutor(agentes.RutaClaudeEfectiva(), agentes.ArgumentosPrevios, carpetaDatos,
            agentes.TopeGastoDiarioUsd, agentes.VersionProbada)
        {
            RutaExclusion = radar.RutaBaseDatosEfectiva(),
            TopePreparacionUsd = agentes.TopePreparacionUsd,
            ModeloExtraerRegistro = SinEspaciosONull(agentes.ModeloExtraerRegistro),
            ModeloRastreo = SinEspaciosONull(agentes.ModeloRastreo),
            ModeloRedactar = SinEspaciosONull(agentes.ModeloRedactar),
            ModeloRevisar = SinEspaciosONull(agentes.ModeloRevisar),
            ModeloMejorarPerfil = SinEspaciosONull(agentes.ModeloMejorarPerfil),
            ModeloResponderFormulario = SinEspaciosONull(agentes.ModeloResponderFormulario),
            ModeloPrepararEntrevista = SinEspaciosONull(agentes.ModeloPrepararEntrevista),
            ModeloMejorarLinkedIn = SinEspaciosONull(agentes.ModeloMejorarLinkedIn),
            ModeloMensajeReclutador = SinEspaciosONull(agentes.ModeloMensajeReclutador),
            EditarPerfil = radar.EditarPerfil
        };
    }

    private static string? SinEspaciosONull(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    /// <summary>
    /// <c>Agentes:ModeloExtraerRegistro</c>, <c>Agentes:ModeloRastreo</c>, <c>Agentes:ModeloRedactar</c>, <c>Agentes:ModeloRevisar</c>, <c>Agentes:ModeloMejorarPerfil</c>, <c>Agentes:ModeloResponderFormulario</c>,
    /// <c>Agentes:ModeloPrepararEntrevista</c>, <c>Agentes:ModeloMejorarLinkedIn</c> y <c>Agentes:ModeloMensajeReclutador</c>, cada uno vacío (el de la definición) o un nombre
    /// de modelo (<see cref="ConstructorArgumentos.EsModeloValido"/>, la misma regla con la que se montan los argumentos).
    /// </summary>
    /// <exception cref="InvalidOperationException">Alguno no es un nombre de modelo válido.</exception>
    public static void ExigirModeloValido(OpcionesAgentes agentes)
    {
        ExigirModeloValido(agentes.ModeloExtraerRegistro, nameof(OpcionesAgentes.ModeloExtraerRegistro));
        ExigirModeloValido(agentes.ModeloRastreo, nameof(OpcionesAgentes.ModeloRastreo));
        ExigirModeloValido(agentes.ModeloRedactar, nameof(OpcionesAgentes.ModeloRedactar));
        ExigirModeloValido(agentes.ModeloRevisar, nameof(OpcionesAgentes.ModeloRevisar));
        ExigirModeloValido(agentes.ModeloMejorarPerfil, nameof(OpcionesAgentes.ModeloMejorarPerfil));
        ExigirModeloValido(agentes.ModeloResponderFormulario, nameof(OpcionesAgentes.ModeloResponderFormulario));
        ExigirModeloValido(agentes.ModeloPrepararEntrevista, nameof(OpcionesAgentes.ModeloPrepararEntrevista));
        ExigirModeloValido(agentes.ModeloMejorarLinkedIn, nameof(OpcionesAgentes.ModeloMejorarLinkedIn));
        ExigirModeloValido(agentes.ModeloMensajeReclutador, nameof(OpcionesAgentes.ModeloMensajeReclutador));
    }

    private static void ExigirModeloValido(string? modelo, string clave)
    {
        if (string.IsNullOrWhiteSpace(modelo)) return;
        if (!ConstructorArgumentos.EsModeloValido(modelo.Trim()))
            throw new InvalidOperationException(
                $"Agentes:{clave} no es un nombre de modelo válido («sonnet», «haiku», «claude-haiku-4-5»…); déjalo vacío para usar el de por defecto.");
    }

    /// <summary>
    /// El ejecutor configurado. El falso solo se admite en modo Local y con una base de datos que no sea la de por
    /// defecto: nunca debe dejar ejecuciones inventadas en la BD de Eduardo.
    /// </summary>
    /// <exception cref="InvalidOperationException">Ejecutor falso con la BD por defecto o en modo Demo.</exception>
    public static IEjecutorClaude Ejecutor(IServiceProvider servicios, OpcionesAgentes agentes, OpcionesRadar radar)
    {
        if (agentes.Ejecutor != TipoEjecutor.Falso)
            return ActivatorUtilities.CreateInstance<EjecutorClaudeCli>(servicios);

        ExigirFalsoPermitido(agentes, radar);
        var falso = new EjecutorClaudeFalso(servicios.GetRequiredService<IClock>());
        falso.CargarDe(CarpetaRespuestasFalso(agentes));
        return falso;
    }

    /// <summary>
    /// El descargador de ofertas: con el ejecutor falso, también el falso (decisión 9 de la F7b: la demo y las pruebas no
    /// salen a internet), con <c>descargas.json</c> de la misma carpeta que las respuestas del ejecutor.
    /// </summary>
    public static IDescargadorOfertas Descargador(OpcionesAgentes agentes) =>
        agentes.Ejecutor == TipoEjecutor.Falso
            ? new DescargadorOfertasFalso().CargarDe(CarpetaRespuestasFalso(agentes))
            : new DescargadorOfertasHttp(new ConectorSeguro(new ResolvedorDnsSistema()));

    /// <summary>
    /// El conversor de .docx a PDF: con el ejecutor falso, también el falso (ni la demo ni los tests abren Word); si no,
    /// Word oculto (<see cref="ConversorPdfWord"/>), que no lanza nada hasta que se le pide una conversión.
    /// </summary>
    public static IConversorPdf ConversorPdf(IServiceProvider servicios, OpcionesAgentes agentes) =>
        agentes.Ejecutor == TipoEjecutor.Falso
            ? new ConversorPdfFalso()
            : ActivatorUtilities.CreateInstance<ConversorPdfWord>(servicios, OpcionesConversorPdf.PorDefecto());

    private static string CarpetaRespuestasFalso(OpcionesAgentes agentes) =>
        string.IsNullOrWhiteSpace(agentes.CarpetaRespuestasFalso)
            ? Path.Combine(AppContext.BaseDirectory, "datos-ejemplo", "agentes")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(agentes.CarpetaRespuestasFalso));

    /// <summary>
    /// Comprueba la configuración de los agentes al arrancar, antes de abrir la BD: el falso, solo en modo Local y con la
    /// BD bajo la carpeta temporal del sistema (<see cref="EstaBajoTemporal"/>); <c>ArgumentosPrevios</c>, solo con el
    /// falso (es para los tests: con el Cli dejaría meter argumentos delante de los de la tarea).
    /// </summary>
    /// <exception cref="InvalidOperationException">La configuración no se admite.</exception>
    public static void ExigirFalsoPermitido(OpcionesAgentes agentes, OpcionesRadar radar)
    {
        if (agentes.Ejecutor != TipoEjecutor.Falso)
        {
            if (agentes.ArgumentosPrevios.Count > 0)
                throw new InvalidOperationException("Agentes:ArgumentosPrevios solo se admite en los tests, nunca con Agentes:Ejecutor=Cli.");
            return;
        }
        if (radar.Modo != ModoEjecucion.Local)
            throw new InvalidOperationException("Agentes:Ejecutor=Falso solo se admite en modo Local.");
        if (!EsTemporal(radar.RutaBaseDatosEfectiva()))
            throw new InvalidOperationException("Agentes:Ejecutor=Falso solo se admite con una base de datos temporal (bajo %TEMP%): usa --RadarEmpleo:RutaBaseDatos.");
    }

    // Las comprobaciones de rutas viven en Services (RutasProtegidas), que también las usa la demo al resembrar.

    /// <inheritdoc cref="RutasProtegidas.EsTemporal"/>
    public static bool EsTemporal(string ruta) => RutasProtegidas.EsTemporal(ruta);

    /// <inheritdoc cref="RutasProtegidas.CarpetaDatosPorDefecto"/>
    public static string CarpetaDatosPorDefecto() => RutasProtegidas.CarpetaDatosPorDefecto();

    /// <inheritdoc cref="RutasProtegidas.CarpetasDatosPosibles"/>
    public static IReadOnlyList<string> CarpetasDatosPosibles() => RutasProtegidas.CarpetasDatosPosibles();

    /// <inheritdoc cref="RutasProtegidas.PerfilesUsuario"/>
    public static IReadOnlyList<string> PerfilesUsuario() => RutasProtegidas.PerfilesUsuario();

    /// <inheritdoc cref="RutasProtegidas.TemporalDelPerfilRegistrado"/>
    public static string? TemporalDelPerfilRegistrado() => RutasProtegidas.TemporalDelPerfilRegistrado();

    /// <inheritdoc cref="RutasProtegidas.EsLaDeVerdad"/>
    public static bool EsLaDeVerdad(string rutaBaseDatos, string carpetaDatos) => RutasProtegidas.EsLaDeVerdad(rutaBaseDatos, carpetaDatos);

    /// <inheritdoc cref="RutasProtegidas.EstaDentro"/>
    public static bool EstaDentro(string ruta, string carpeta) => RutasProtegidas.EstaDentro(ruta, carpeta);

    /// <inheritdoc cref="RutasProtegidas.RutaReal"/>
    public static string RutaReal(string ruta) => RutasProtegidas.RutaReal(ruta);

    /// <inheritdoc cref="RutasProtegidas.EstaBajoTemporal"/>
    public static bool EstaBajoTemporal(string rutaBaseDatos, string carpetaTemporal) => RutasProtegidas.EstaBajoTemporal(rutaBaseDatos, carpetaTemporal);
}
