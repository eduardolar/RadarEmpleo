using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// ResponderFormulario (F10b, apartado 3.5 del plan): manda a Claude, sin herramientas, las preguntas que Eduardo ha pegado en
/// la hoja de una solicitud por portal, con la ficha, el texto del CV de la solicitud, el perfil y sus respuestas habituales
/// (<see cref="PromptResponderFormulario"/>), y guarda en <c>ResultadoJson</c> una respuesta por pregunta ya comprobada
/// (<see cref="SalidaResponderFormulario"/>). No toca el envío ni el perfil. Las preguntas no salen de la BD: las guarda en
/// memoria la cola (<see cref="ColaEjecuciones.EncolarDeEnvioAsync"/>). Es scoped: el procesador usa la misma instancia para
/// preparar y aplicar, y entre medias guarda aquí lo que se mandó.
/// </summary>
public sealed class ManejadorResponderFormulario(IDbContextFactory<AppDbContext> factory, ILectorCurriculum lector,
    LectorAdjuntos adjuntos, ColaEjecuciones cola, OpcionesEjecutor opciones) : IManejadorTareaDeEnvio
{
    public const string MensajeSoloDesdeLaHoja = "Las preguntas del formulario se pegan en la hoja de la solicitud: pégalas otra vez ahí.";
    public const string MensajeSinHoja = "Este envío es por correo: no tiene formulario.";
    public const string MensajeEnvioBorrado = "La solicitud ya no existe: no se han respondido las preguntas.";
    public const string MensajeSinPreguntas = "Se han perdido las preguntas (la app se ha reiniciado): pégalas otra vez.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    // Lo que se mandó a Claude. Lo apunta ConstruirAsync y lo lee AplicarAsync.
    private DatosResponderFormulario? _mandado;

    /// <summary>La de <see cref="DefinicionesTareas.ResponderFormulario"/>, con el modelo de la configuración si lo hay.</summary>
    public DefinicionTarea Definicion { get; } = DefinicionesTareas.ResponderFormulario.ConModelo(opciones.ModeloResponderFormulario);

    /// <summary>Suelta o al reintentar no tiene las preguntas: solo se encola desde la hoja.</summary>
    public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion) =>
        Task.FromException<bool>(new ReglaNegocioException(MensajeSoloDesdeLaHoja));

    public async Task<int?> ValidarEnvioAsync(int envioId, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var envio = await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == envioId, cancelacion);
        if (envio is null) return null;
        Exigir(envio);
        return envio.CandidaturaId;
    }

    /// <summary>Nada más que mirar: el envío ya lo ha comprobado <see cref="ValidarEnvioAsync"/> y las preguntas, quien las parte.</summary>
    public Task<bool> ValidarEntradaAsync(int? candidaturaId, string entrada, CancellationToken cancelacion) => Task.FromResult(true);

    /// <summary>
    /// Sin Claude ni gasto, y como error (no se ha respondido nada), si se han perdido las preguntas o si mientras esperaba
    /// turno el envío se ha borrado o ya no está pendiente.
    /// </summary>
    public async Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion)
    {
        if (cola.TomarEntrada(ejecucion.Id) is not { } entrada) throw new ReglaNegocioException(MensajeSinPreguntas);
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var envio = await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == ejecucion.EnvioId, cancelacion);
        if (envio is null) throw new ReglaNegocioException(MensajeEnvioBorrado);
        if (!envio.PuedeDecirQueLaEnviaste) throw new ReglaNegocioException(Envio.MensajeNoPendientePortal);
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).FirstAsync(c => c.Id == envio.CandidaturaId, cancelacion);

        var perfil = (await lector.LeerPerfilAsync(cancelacion)).Texto;
        var habituales = RespuestasHabituales.Leer(AnalizadorPerfil.Analizar(perfil).Secciones).Respuestas;
        _mandado = new DatosResponderFormulario(candidatura.Empresa.Nombre, candidatura.Puesto, entrada.Split('\n'), habituales, perfil,
            await TextoCvAsync(db, envio, cancelacion));
        var argumentos = ConstructorArgumentos.Construir(Definicion, Prompts.Esquema(Definicion), new ValoresArgumentos(contexto.CarpetaDatos));
        return PreparacionTarea.ConClaude(contexto.Peticion(Definicion, argumentos, PromptResponderFormulario.Montar(_mandado)));
    }

    public Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion)
    {
        if (_mandado is null) throw new ReglaNegocioException(MensajesEjecucion.Inesperado);
        var respuestas = SalidaResponderFormulario.Validar(respuesta.SalidaEstructurada, _mandado);
        return Task.FromResult(new ResultadoTarea(SalidaResponderFormulario.Resumen(respuestas), Guardar(respuestas)));
    }

    /// <summary>Lo que se guarda en <c>ResultadoJson</c>, para leerlo con <see cref="LeerGuardado"/>.</summary>
    public static string Guardar(IReadOnlyList<RespuestaFormularioDto> respuestas) => JsonSerializer.Serialize(respuestas, Json);

    /// <summary>Lo guardado con <see cref="Guardar"/>, o una lista vacía si falta o no se puede leer.</summary>
    public static IReadOnlyList<RespuestaFormularioDto> LeerGuardado(string? json)
    {
        if (json is null) return [];
        try
        {
            return JsonSerializer.Deserialize<List<RespuestaFormularioDto>>(json, Json) is { } leidas && !leidas.Any(r => r is null) ? leidas : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Solo de una solicitud por portal que sigue pendiente de que Eduardo la envíe.</summary>
    private static void Exigir(Envio envio)
    {
        if (envio.Canal == CanalEnvio.Correo) throw new ReglaNegocioException(MensajeSinHoja, CodigosEnvio.NoEsPortal);
        if (!envio.PuedeDecirQueLaEnviaste) throw new ReglaNegocioException(Envio.MensajeNoPendientePortal, CodigosEnvio.NoConfirmable);
    }

    /// <summary>El texto del .docx del CV que va en la solicitud (<see cref="LectorAdjuntos.TextoDocx"/>), o null.</summary>
    private async Task<string?> TextoCvAsync(AppDbContext db, Envio envio, CancellationToken cancelacion)
    {
        var ids = envio.LeerAdjuntos().Select(a => a.DocumentoId).ToList();
        var cv = await db.Documentos.AsNoTracking()
            .FirstOrDefaultAsync(d => ids.Contains(d.Id) && d.CandidaturaId == envio.CandidaturaId && d.Tipo == TipoDocumento.CV, cancelacion);
        var semana = await db.Preparaciones.AsNoTracking()
            .Where(p => p.Id == envio.PreparacionId && p.CandidaturaId == envio.CandidaturaId)
            .Select(p => p.CarpetaSemana).FirstOrDefaultAsync(cancelacion);
        return cv is null || semana is null ? null : adjuntos.TextoDocx(cv, semana);
    }
}
