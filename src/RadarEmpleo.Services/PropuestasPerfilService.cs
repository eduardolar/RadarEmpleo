using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services;

/// <summary>
/// Los códigos fijos de los 409 de «Mejorar el perfil» (la extensión <c>codigo</c>); los de guardar el perfil son los de
/// <see cref="CodigosPerfil"/> (con <see cref="CodigosPerfil.Cambiado"/> si el perfil ya no es del que salieron).
/// </summary>
public static class CodigosPropuestasPerfil
{
    /// <summary>Ya hay una MejorarPerfil en cola o en curso: el 409 trae su <c>ejecucionId</c> para seguirla.</summary>
    public const string EnMarcha = "MejoraPerfilEnMarcha";

    /// <summary>La ejecución no tiene propuestas: no ha terminado, terminó mal o no se pueden leer.</summary>
    public const string SinPropuestas = "SinPropuestas";

    /// <summary>Estas propuestas ya se guardaron en el perfil.</summary>
    public const string YaAplicadas = "PropuestasYaAplicadas";
}

/// <summary>
/// Las propuestas de MejorarPerfil (F14b) que guarda su ejecución (<see cref="PropuestasPerfilGuardadas"/>): verlas, con si
/// todavía se pueden aplicar, y guardar en el perfil las que Eduardo acepta, todas a la vez y una sola vez.
/// </summary>
public sealed class PropuestasPerfilService(IDbContextFactory<AppDbContext> factory, ILectorCurriculum lector, PerfilService perfil, IClock reloj,
    ILogger<PropuestasPerfilService> log)
{
    public const string MensajeEnCurso = "Claude todavía está leyendo el perfil: las propuestas saldrán cuando termine.";
    public const string MensajeTerminoMal = "Esta tarea de Claude no terminó bien, así que no tiene propuestas.";
    public const string MensajeIlegibles = "No se pueden leer las propuestas de esta tarea de Claude.";
    public const string MensajeYaAplicadas = "Estas propuestas ya se han guardado en el perfil.";
    public const string MensajePerfilCambiado =
        "Has cambiado el perfil desde que Claude lo leyó, así que estas propuestas ya no sirven. Pide otras.";

    /// <summary>Un id que no es de esta tanda (sin nombrarlo: el id es interno).</summary>
    public const string MensajeNoExiste =
        "Alguna de las propuestas marcadas ya no está entre las de Claude. Vuelve a abrir las propuestas y márcalas otra vez.";

    /// <summary>Un id que viene dos veces (sin nombrarlo: el id es interno).</summary>
    public const string MensajeRepetida = "Has marcado la misma propuesta dos veces. Vuelve a abrir las propuestas y márcalas otra vez.";

    /// <summary>
    /// Las propuestas de la ejecución <paramref name="ejecucionId"/> o, si es null, las de la última MejorarPerfil que terminó
    /// bien. Null si no existe (o no es una MejorarPerfil) o no hay ninguna.
    /// </summary>
    /// <param name="motivoNoEditable">Por qué desde esta petición no se puede guardar el perfil (lo decide la API), o null.</param>
    /// <exception cref="ReglaNegocioException">La ejecución no tiene propuestas (<see cref="CodigosPropuestasPerfil.SinPropuestas"/>).</exception>
    public async Task<PropuestasPerfilDto?> ObtenerAsync(int? ejecucionId, string? motivoNoEditable, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var ejecucion = ejecucionId is { } id
            ? await BuscarAsync(db, id, cancelacion)
            : await db.EjecucionesAgente.AsNoTracking()
                .Where(e => e.Tarea == TareaAgente.MejorarPerfil && e.Estado == EstadoEjecucion.Ok)
                .OrderByDescending(e => e.Id)
                .FirstOrDefaultAsync(cancelacion);
        if (ejecucion is null) return null;

        var guardadas = Guardadas(ejecucion);
        var cambiado = await lector.LeerHashAsync(ArchivoVigilado.Perfil, cancelacion) != guardadas.HashPerfil;
        var motivo = guardadas.Aplicadas is not null ? MensajeYaAplicadas : cambiado ? MensajePerfilCambiado : motivoNoEditable;
        return new PropuestasPerfilDto(ejecucion.Id, ejecucion.Fin ?? ejecucion.FechaAlta, guardadas.HashPerfil,
            guardadas.Propuestas, guardadas.Descartadas, guardadas.Aplicadas ?? [], guardadas.FechaAplicadas,
            cambiado, motivo is null, motivo);
    }

    /// <summary>
    /// Guarda en el perfil las propuestas <see cref="AplicarPropuestasPerfilDto.Ids"/> de la ejecución, todas de una vez
    /// (<see cref="AplicadorPropuestasPerfil"/>), y lo apunta en la ejecución para no guardarlas dos veces. Con la lista vacía
    /// no hace nada. Devuelve el perfil como ha quedado, o null si la ejecución no existe.
    /// </summary>
    /// <exception cref="ValidacionException">Un id que no es de esta mejora o repetido, o juntas dejan mal una sección (400, <c>ids</c>).</exception>
    /// <exception cref="ReglaNegocioException">
    /// Sin propuestas, ya guardadas o el perfil ya no es del que salieron (<see cref="CodigosPerfil.Cambiado"/>), o lo que dé
    /// <see cref="PerfilService.GuardarAsync"/> (409 con su código).
    /// </exception>
    public async Task<PerfilDto?> AplicarAsync(int ejecucionId, AplicarPropuestasPerfilDto peticion)
    {
        PropuestasPerfilGuardadas guardadas;
        await using (var db = await factory.CreateDbContextAsync())
        {
            if (await BuscarAsync(db, ejecucionId, default) is not { } ejecucion) return null;
            guardadas = Guardadas(ejecucion);
        }
        var aceptadas = Aceptadas(guardadas, peticion.Ids);
        if (aceptadas.Count == 0) return await perfil.ObtenerAsync(motivoNoEditable: null);
        if (guardadas.Aplicadas is not null) throw new ReglaNegocioException(MensajeYaAplicadas, CodigosPropuestasPerfil.YaAplicadas);
        if (peticion.Hash != guardadas.HashPerfil) throw new ReglaNegocioException(MensajePerfilCambiado, CodigosPerfil.Cambiado);

        PerfilDto guardado;
        try
        {
            guardado = await perfil.GuardarAsync(guardadas.HashPerfil,
                texto => AplicadorPropuestasPerfil.Aplicar(DocumentoPerfil.Partir(texto), aceptadas));
        }
        catch (ReglaNegocioException error) when (error.Codigo == CodigosPerfil.Cambiado)
        {
            // Con dos «aplicar» a la vez, el segundo ve el perfil ya cambiado por el primero: eso es «ya guardadas».
            await using var db = await factory.CreateDbContextAsync();
            if (await BuscarAsync(db, ejecucionId, default) is { } ejecucion
                && ManejadorMejorarPerfil.LeerGuardado(ejecucion.ResultadoJson)?.Aplicadas is not null)
                throw new ReglaNegocioException(MensajeYaAplicadas, CodigosPropuestasPerfil.YaAplicadas);
            throw new ReglaNegocioException(MensajePerfilCambiado, CodigosPerfil.Cambiado);
        }
        catch (ReglaNegocioException error) when (error.Codigo == CodigosPerfil.GuardadoSinComprobar)
        {
            // Ya está en el perfil aunque no se haya podido comprobar: se apunta igual.
            await ApuntarAsync(ejecucionId, guardadas, aceptadas);
            throw;
        }
        await ApuntarAsync(ejecucionId, guardadas, aceptadas);
        return guardado;
    }

    private static Task<EjecucionAgente?> BuscarAsync(AppDbContext db, int id, CancellationToken cancelacion) =>
        db.EjecucionesAgente.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.Tarea == TareaAgente.MejorarPerfil, cancelacion);

    private static PropuestasPerfilGuardadas Guardadas(EjecucionAgente ejecucion) => ejecucion.Estado switch
    {
        EstadoEjecucion.EnCola or EstadoEjecucion.EnCurso => throw new ReglaNegocioException(MensajeEnCurso, CodigosPropuestasPerfil.SinPropuestas),
        not EstadoEjecucion.Ok => throw new ReglaNegocioException(MensajeTerminoMal, CodigosPropuestasPerfil.SinPropuestas),
        _ => ManejadorMejorarPerfil.LeerGuardado(ejecucion.ResultadoJson)
            ?? throw new ReglaNegocioException(MensajeIlegibles, CodigosPropuestasPerfil.SinPropuestas)
    };

    private static List<PropuestaPerfil> Aceptadas(PropuestasPerfilGuardadas guardadas, IReadOnlyList<int> ids)
    {
        var vistas = new HashSet<int>();
        foreach (var id in ids)
        {
            if (!guardadas.Propuestas.Any(p => p.Id == id)) throw new ValidacionException(MensajeNoExiste, "ids");
            if (!vistas.Add(id)) throw new ValidacionException(MensajeRepetida, "ids");
        }
        return guardadas.Propuestas.Where(p => vistas.Contains(p.Id)).ToList();
    }

    /// <summary>
    /// Apunta en la ejecución las que se han guardado. Es lo último y el perfil ya está escrito: si falla, solo se registra
    /// (sin nada del perfil) y la respuesta sigue siendo la del guardado. Aplicarlas otra vez daría 409 por el hash.
    /// </summary>
    private async Task ApuntarAsync(int ejecucionId, PropuestasPerfilGuardadas guardadas, List<PropuestaPerfil> aceptadas)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync();
            var ejecucion = await db.EjecucionesAgente.SingleAsync(e => e.Id == ejecucionId);
            ejecucion.CambiarResultado(ManejadorMejorarPerfil.Guardar(
                guardadas with { Aplicadas = aceptadas.Select(p => p.Id).ToList(), FechaAplicadas = reloj.AhoraUtc }));
            await db.SaveChangesAsync();
        }
        catch (Exception error) when (error is DbUpdateException or InvalidOperationException)
        {
            // ReglaNegocioException hereda de InvalidOperationException: también entra aquí.
            log.LogError(error, "Propuestas {Ids} de la ejecución {Ejecucion} guardadas en el perfil, pero sin poder apuntarlas.",
                string.Join(",", aceptadas.Select(p => p.Id)), ejecucionId);
        }
    }
}
