using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// MejorarPerfil (F14b): manda a Claude, sin herramientas, el perfil de búsqueda con sus líneas numeradas y las candidaturas
/// más recientes (<see cref="PromptMejorarPerfil"/>), y guarda en <c>ResultadoJson</c> sus propuestas ya comprobadas
/// (<see cref="SalidaMejorarPerfil"/>), cada una con el «antes» que pone la app, y el hash de los bytes de los que salieron
/// las líneas (<see cref="PropuestasPerfilGuardadas"/>). <b>No escribe el perfil</b>: Eduardo acepta las que quiera desde la
/// app. Si el perfil cambia mientras Claude trabaja, sus números ya no son los del archivo: acaba en Error sin guardar nada.
/// Es scoped: el procesador usa la misma instancia para preparar y aplicar, y entre medias guarda aquí lo que se mandó.
/// </summary>
public sealed class ManejadorMejorarPerfil(IDbContextFactory<AppDbContext> factory, ILectorCurriculum lector, RutasCurriculum rutas,
    OpcionesEjecutor opciones) : IManejadorTarea
{
    public const string MensajeSinSecciones =
        "El perfil no está dividido en apartados con su título de sección, y la app solo cambia lo que hay dentro de cada apartado: no hay nada que proponer. Divídelo en apartados en perfil-busqueda.md y vuelve a pedir propuestas.";
    public const string MensajeDemasiadoLargo = "El perfil tiene demasiadas líneas para mandarlo a Claude.";
    public const string MensajeSinCandidaturas = "Todavía no hay candidaturas: no hay nada en qué apoyar las propuestas.";
    /// <summary>El perfil ha cambiado mientras Claude trabajaba (no después, como el de PropuestasPerfilService).</summary>
    public const string MensajePerfilCambiado =
        "El perfil ha cambiado mientras Claude lo leía, así que sus propuestas no se han guardado. Pide otras.";

    private static readonly JsonSerializerOptions Guardado = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private static readonly JsonSerializerOptions LecturaGuardado = new(Guardado)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    // Lo que se mandó: el perfil partido y el hash de sus bytes. Lo apunta ConstruirAsync y lo lee AplicarAsync.
    private (DocumentoPerfil Perfil, string Hash)? _mandado;

    /// <summary>La de <see cref="DefinicionesTareas.MejorarPerfil"/>, con el modelo de la configuración si lo hay.</summary>
    public DefinicionTarea Definicion { get; } = DefinicionesTareas.MejorarPerfil.ConModelo(opciones.ModeloMejorarPerfil);

    public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion)
    {
        if (candidaturaId is not null) throw new ValidacionException("Esta tarea no va con una candidatura.", "candidaturaId");
        // La API ya da 403 al lanzar y al reintentar; esto cubre cualquier otro camino de encolar.
        if (!opciones.EditarPerfil) throw new ReglaNegocioException(PerfilService.MensajeEditarPerfilApagado);
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);
        if (!File.Exists(rutas.Perfil)) throw new ReglaNegocioException(RutasCurriculum.MensajeSinPerfil);
        return Task.FromResult(true);
    }

    /// <summary>
    /// Sin Claude ni gasto si el perfil no se podría guardar (no es UTF-8 o pasa de 60.000 caracteres), no tiene secciones o
    /// no cabe; sin candidaturas termina en Ok sin propuestas.
    /// </summary>
    public async Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion)
    {
        var leido = await lector.LeerPerfilAsync(cancelacion);
        if (leido.CaracteresUtf8 is not { } caracteres) throw new ReglaNegocioException(TextoCurriculum.MensajeNoUtf8(RutasCurriculum.ArchivoPerfil));
        if (caracteres > EscritorPerfil.MaximoCaracteres) throw new ReglaNegocioException(PerfilService.MensajeYaDemasiadoLargo);
        var perfil = DocumentoPerfil.Partir(leido.Texto);
        if (perfil.Secciones.Count == 0) throw new ReglaNegocioException(MensajeSinSecciones);
        if (PromptMejorarPerfil.PerfilNumerado(perfil).Length > PromptMejorarPerfil.LargoPerfil) throw new ReglaNegocioException(MensajeDemasiadoLargo);
        _mandado = (perfil, leido.Hash);

        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var total = await db.Candidaturas.CountAsync(cancelacion);
        if (total == 0)
            return PreparacionTarea.Terminada(new ResultadoTarea(MensajeSinCandidaturas, Guardar(new PropuestasPerfilGuardadas(leido.Hash, [], []))));
        var candidaturas = await db.Candidaturas.AsNoTracking()
            .OrderByDescending(c => c.FechaDeteccion).ThenByDescending(c => c.Id)
            .Take(PromptMejorarPerfil.MaximoCandidaturas)
            .Select(c => new CandidaturaParaPerfil(c.Puesto, c.Encaje, c.Estado, c.MotivoDescarte, c.MotivoDescarteTexto, c.Pega))
            .ToListAsync(cancelacion);

        var prompt = PromptMejorarPerfil.Montar(perfil, candidaturas, total);
        var argumentos = ConstructorArgumentos.Construir(Definicion, Prompts.Esquema(Definicion), new ValoresArgumentos(contexto.CarpetaDatos));
        return PreparacionTarea.ConClaude(contexto.Peticion(Definicion, argumentos, prompt));
    }

    /// <summary>
    /// Comprueba la salida contra el perfil que se mandó y que el archivo sigue siendo ese (por su hash); si no, no guarda
    /// nada: <see cref="MensajePerfilCambiado"/>.
    /// </summary>
    public async Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion)
    {
        if (_mandado is not var (perfil, hash)) throw new ReglaNegocioException(MensajesEjecucion.Inesperado);
        var validadas = SalidaMejorarPerfil.Validar(respuesta.SalidaEstructurada, perfil);
        if (await lector.LeerHashAsync(ArchivoVigilado.Perfil, cancelacion) != hash) throw new ReglaNegocioException(MensajePerfilCambiado);
        return new ResultadoTarea(Resumen(validadas), Guardar(new PropuestasPerfilGuardadas(hash, validadas.Propuestas, validadas.Descartadas)));
    }

    /// <summary>«Claude propone 3 cambios en el perfil. 1 se ha descartado por no cumplir las reglas.»</summary>
    public static string Resumen(PropuestasValidadas v) =>
        (v.Propuestas.Count switch { 0 => "Claude no propone ningún cambio en el perfil.", 1 => "Claude propone 1 cambio en el perfil.",
            var n => $"Claude propone {n} cambios en el perfil." })
        + (v.Descartadas.Count switch { 0 => "", 1 => " 1 se ha descartado por no cumplir las reglas.",
            var n => $" {n} se han descartado por no cumplir las reglas." });

    /// <summary>Lo que se guarda en <c>ResultadoJson</c> (también al apuntar las aplicadas), para leerlo con <see cref="LeerGuardado"/>.</summary>
    public static string Guardar(PropuestasPerfilGuardadas guardadas) => JsonSerializer.Serialize(guardadas, Guardado);

    /// <summary>Lo que se ha guardado en <c>ResultadoJson</c>, con las mismas opciones, o null si falta o no se puede leer.</summary>
    public static PropuestasPerfilGuardadas? LeerGuardado(string? json)
    {
        if (json is null) return null;
        try
        {
            return JsonSerializer.Deserialize<PropuestasPerfilGuardadas>(json, LecturaGuardado) is { } leido
                && !leido.Propuestas.Any(p => p is null) && !leido.Descartadas.Any(d => d is null)
                ? leido
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
