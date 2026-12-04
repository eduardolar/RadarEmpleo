using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Services;

/// <summary>
/// Envíos de candidaturas por correo (F9, apartado 2.4 del plan): crear el borrador con la vista previa, cambiarlo,
/// descartarlo y verlo. Enviarlo (<c>ConfirmarAsync</c>) llega aparte. Los métodos devuelven null si la candidatura o el
/// envío no existen (404); los datos que no valen lanzan <see cref="ValidacionException"/> (400) y lo que no se puede,
/// <see cref="ReglaNegocioException"/> con su <see cref="CodigosEnvio"/> (409). La cuenta «De» la pone siempre el servidor:
/// la conectada al crear o al editar, o "" si no hay ninguna.
/// </summary>
public sealed class EnviosService(IDbContextFactory<AppDbContext> factory, IClock reloj, IConexionCorreo conexion,
    LectorAdjuntos lector, OpcionesCorreo opciones)
{
    public const string CampoCanal = "canal";

    /// <summary>Veces que se intenta descartar si otra petición cambia el envío entre medias.</summary>
    private const int IntentosCancelar = 3;

    public const string MensajeSoloCorreo = "De momento las candidaturas solo se pueden enviar por correo.";
    public const string MensajeResumenCambiado =
        "El correo ha cambiado desde que abriste la vista previa (en otra pestaña o un PDF en el disco): vuelve a cargarla.";
    public const string AvisoSoloACuentaConectada =
        "Modo prueba: de momento solo se puede enviar a tu propia cuenta de correo.";

    /// <summary>
    /// Crea el borrador del correo en EsperaTuOk: los PDF de la última preparación Lista, el destino del último envío a la
    /// misma empresa (o el de la preparación, o vacío) y el asunto y el cuerpo de <see cref="PlantillaCorreo"/>. Si solo
    /// falla la carta, va el CV y la respuesta lleva un aviso de por qué (<see cref="LectorAdjuntos.LeerParaBorrador"/>).
    /// Null si la candidatura no existe.
    /// </summary>
    /// <exception cref="ValidacionException">El canal no es <c>Correo</c>.</exception>
    /// <exception cref="ReglaNegocioException">Los de <see cref="ReglasEnvio.Comprobar"/> (<see cref="CodigosEnvio.Activo"/>
    /// con <c>envioActivoId</c>…) y lo que falle con el CV (<see cref="LectorAdjuntos.Leer"/>).</exception>
    public async Task<EnvioDto?> CrearAsync(int candidaturaId, CrearEnvioRequest peticion, CancellationToken cancelacion = default)
    {
        if (peticion.Canal != CanalEnvio.Correo) throw new ValidacionException(MensajeSoloCorreo, CampoCanal);
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).Include(c => c.Documentos)
            .FirstOrDefaultAsync(c => c.Id == candidaturaId, cancelacion);
        if (candidatura is null) return null;

        var preparaciones = await db.Preparaciones.AsNoTracking().Where(p => p.CandidaturaId == candidaturaId).ToListAsync(cancelacion);
        var envios = await db.Envios.AsNoTracking().Where(e => e.CandidaturaId == candidaturaId).ToListAsync(cancelacion);
        var preparacion = ReglasEnvio.Comprobar(candidatura, preparaciones, envios);
        var (adjuntos, avisoCarta) = lector.LeerParaBorrador(preparacion, candidatura.Documentos);

        var (de, nombre) = CuentaConectada();
        var correo = PlantillaCorreo.Proponer(candidatura.Puesto, candidatura.Empresa.Nombre, nombre,
            conCarta: adjuntos.Any(a => a.Tipo == TipoDocumento.Carta));
        var envio = Envio.Nuevo(candidaturaId, preparacion.Id, de, await DestinoPropuestoAsync(db, candidatura, preparacion, cancelacion),
            correo.Asunto, correo.Cuerpo, adjuntos.Select(a => a.Adjunto).ToList(), reloj.AhoraUtc);
        db.Envios.Add(envio);
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateException error) when (ErroresBaseDatos.EsViolacionUnica(error, out _))
        {
            // Otra petición ha creado el suyo entre medias (doble clic, otra pestaña): es el que se abre.
            db.ChangeTracker.Clear();
            var otros = await db.Envios.AsNoTracking().Where(e => e.CandidaturaId == candidaturaId).ToListAsync(cancelacion);
            ReglasEnvio.Comprobar(candidatura, preparaciones, otros);
            // El otro ya no ocupa (se ha descartado justo después): sigue siendo que no se ha podido crear este.
            throw new ReglaNegocioException(ReglasEnvio.MensajeActivo, CodigosEnvio.Activo);
        }
        return await ADtoAsync(db, envio, cancelacion, avisoCarta);
    }

    /// <summary>
    /// Cambia el borrador (para, asunto, cuerpo y si va la carta), con la cuenta conectada ahora en «De» y los PDF releídos,
    /// y devuelve el resumen nuevo. Null si no existe.
    /// </summary>
    /// <exception cref="ValidacionException">Un campo no vale (<c>para</c>, <c>asunto</c>, <c>cuerpo</c>, <c>adjuntosIds</c>).</exception>
    /// <exception cref="ReglaNegocioException">No está en EsperaTuOk (<see cref="CodigosEnvio.NoEditable"/>), el resumen no es
    /// el actual (<see cref="CodigosEnvio.ResumenCambiado"/>), su preparación ya no está Lista o no es de su candidatura
    /// (<see cref="CodigosEnvio.SinPreparacionLista"/>) o los de <see cref="LectorAdjuntos.Leer"/>.</exception>
    public async Task<EnvioDto?> EditarAsync(int id, EditarCorreoEnvioRequest peticion, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (await db.Envios.FirstOrDefaultAsync(e => e.Id == id, cancelacion) is not { } envio) return null;
        if (!envio.PuedeEditar) throw new ReglaNegocioException(Envio.MensajeNoEditable, CodigosEnvio.NoEditable);
        if (!string.Equals(envio.HashResumen, peticion.HashResumen, StringComparison.OrdinalIgnoreCase))
            throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);
        if (peticion.AdjuntosIds is null) throw new ValidacionException("Faltan los adjuntos.", LectorAdjuntos.CampoAdjuntos);

        var preparacion = await PreparacionDelEnvioAsync(db, envio, cancelacion);
        var documentos = await db.Documentos.AsNoTracking().Where(d => d.CandidaturaId == envio.CandidaturaId).ToListAsync(cancelacion);
        var adjuntos = lector.Leer(preparacion, documentos, peticion.AdjuntosIds.Distinct().ToList());
        envio.EditarCorreo(CuentaConectada().Cuenta, peticion.Para, peticion.Asunto, peticion.Cuerpo,
            adjuntos.Select(a => a.Adjunto).ToList());
        await GuardarEdicionAsync(db, envio, cancelacion);
        return await ADtoAsync(db, envio, cancelacion);
    }

    /// <summary>
    /// Descarta el borrador (EsperaTuOk → Cancelada): deja de ocupar y se puede preparar otro. Solo eso: decir que uno sin
    /// confirmar no salió es otra operación, para que un «Descartar borrador» con datos viejos nunca lo marque. Null si no existe.
    /// </summary>
    /// <exception cref="ReglaNegocioException">En cualquier otro estado (<see cref="CodigosEnvio.NoEditable"/>), también si
    /// ha dejado de ser un borrador entre medias, sin tocar nada. Si solo se ha editado entre medias, se descarta igual.</exception>
    public async Task<EnvioDto?> CancelarAsync(int id, CancellationToken cancelacion = default)
    {
        for (var intento = 1; ; intento++)
        {
            await using var db = await factory.CreateDbContextAsync(cancelacion);
            if (await db.Envios.FirstOrDefaultAsync(e => e.Id == id, cancelacion) is not { } envio) return null;
            envio.Cancelar(reloj.AhoraUtc);
            try
            {
                await db.SaveChangesAsync(cancelacion);
            }
            catch (DbUpdateConcurrencyException) when (intento < IntentosCancelar)
            {
                // Otra petición lo ha cambiado: se vuelve a leer y se mira otra vez si se puede.
                continue;
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ReglaNegocioException(Envio.MensajeNoEditable, CodigosEnvio.NoEditable);
            }
            return await ADtoAsync(db, envio, cancelacion);
        }
    }

    public async Task<EnvioDto?> ObtenerAsync(int id, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        return await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancelacion) is { } envio
            ? await ADtoAsync(db, envio, cancelacion)
            : null;
    }

    /// <summary>Los de la candidatura, del más nuevo al más viejo. Null si la candidatura no existe.</summary>
    public async Task<List<EnvioDto>?> ListarAsync(int candidaturaId, CancellationToken cancelacion = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        if (!await db.Candidaturas.AnyAsync(c => c.Id == candidaturaId, cancelacion)) return null;
        var envios = await db.Envios.AsNoTracking().Where(e => e.CandidaturaId == candidaturaId).OrderByDescending(e => e.Id)
            .ToListAsync(cancelacion);
        var dtos = new List<EnvioDto>(envios.Count);
        foreach (var envio in envios) dtos.Add(await ADtoAsync(db, envio, cancelacion));
        return dtos;
    }

    /// <summary>
    /// La preparación de la que salen los adjuntos de <paramref name="envio"/>, siempre de SU candidatura (la clave foránea
    /// no impide que un envío apunte a la preparación de otra) y Lista.
    /// </summary>
    /// <exception cref="ReglaNegocioException"><see cref="CodigosEnvio.SinPreparacionLista"/>.</exception>
    internal static async Task<Preparacion> PreparacionDelEnvioAsync(AppDbContext db, Envio envio, CancellationToken cancelacion) =>
        await db.Preparaciones.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == envio.PreparacionId && p.CandidaturaId == envio.CandidaturaId
                                      && p.Estado == EstadoPreparacion.Lista, cancelacion)
        ?? throw new ReglaNegocioException(ReglasEnvio.MensajeSinPreparacionLista, CodigosEnvio.SinPreparacionLista);

    /// <summary>La cuenta conectada ahora y su nombre; "" y null si no hay ninguna (también si ha caducado).</summary>
    private (string Cuenta, string? Nombre) CuentaConectada() =>
        conexion.Estado() is { Estado: EstadoConexionCorreo.Conectado, Cuenta: { } cuenta } estado ? (cuenta, estado.Nombre) : ("", null);

    /// <summary>
    /// El primer destino válido de: los envíos a la misma empresa que salieron o quedaron sin confirmar (el último primero),
    /// los demás envíos a esa empresa en los que se escribió uno (también descartados, el último primero) y el
    /// <see cref="Preparacion.DestinoCorreo"/>. Si ninguno vale, vacío.
    /// </summary>
    private static async Task<string> DestinoPropuestoAsync(AppDbContext db, Candidatura candidatura, Preparacion preparacion,
        CancellationToken cancelacion)
    {
        var anteriores = await db.Envios.AsNoTracking()
            .Where(e => e.Destino != "" && e.Candidatura.EmpresaId == candidatura.EmpresaId)
            .Select(e => new { e.Id, e.Estado, e.Destino }).ToListAsync(cancelacion);
        var candidatos = anteriores
            .OrderByDescending(e => e.Estado is EstadoEnvio.Enviada or EstadoEnvio.SinConfirmar).ThenByDescending(e => e.Id)
            .Select(e => e.Destino).Append(preparacion.DestinoCorreo);
        foreach (var candidato in candidatos)
        {
            try
            {
                if (ValidacionCorreo.Destino(candidato, obligatoria: false) is { Length: > 0 } valido) return valido;
            }
            catch (ValidacionException)
            {
                // No vale (guardado con otras reglas, o la preparación): el siguiente.
            }
        }
        return "";
    }

    /// <summary>
    /// Guarda el borrador editado. Si otra petición lo ha cambiado entre medias (su estado o su resumen), no guarda nada:
    /// <see cref="CodigosEnvio.NoEditable"/> si ya no es un borrador y si no <see cref="CodigosEnvio.ResumenCambiado"/>. Si
    /// no ha cambiado nada, EF no manda el UPDATE (ni comprueba la concurrencia): entonces se relee para no responder con
    /// un borrador que ya no lo es.
    /// </summary>
    private static async Task GuardarEdicionAsync(AppDbContext db, Envio envio, CancellationToken cancelacion)
    {
        try
        {
            if (db.ChangeTracker.HasChanges())
            {
                await db.SaveChangesAsync(cancelacion);
                return;
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            // Lo de abajo dice qué ha pasado.
        }
        var actual = await db.Envios.AsNoTracking().FirstOrDefaultAsync(e => e.Id == envio.Id, cancelacion);
        if (actual is null || !actual.PuedeEditar) throw new ReglaNegocioException(Envio.MensajeNoEditable, CodigosEnvio.NoEditable);
        if (actual.HashResumen != envio.HashResumen) throw new ReglaNegocioException(MensajeResumenCambiado, CodigosEnvio.ResumenCambiado);
    }

    private static TipoAdjunto? Tipo(Documento? documento) => documento?.Tipo switch
    {
        TipoDocumento.CV => TipoAdjunto.Cv,
        TipoDocumento.Carta => TipoAdjunto.Carta,
        _ => null
    };

    /// <param name="avisoCarta">El de un borrador recién creado sin la carta (solo sale en esa respuesta).</param>
    private async Task<EnvioDto> ADtoAsync(AppDbContext db, Envio e, CancellationToken cancelacion, string? avisoCarta = null)
    {
        var avisos = new List<string>();
        if (avisoCarta is not null) avisos.Add(avisoCarta);
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).FirstAsync(c => c.Id == e.CandidaturaId, cancelacion);
        var deLaEmpresa = await db.Candidaturas.AsNoTracking().Where(c => c.EmpresaId == candidatura.EmpresaId).ToListAsync(cancelacion);
        var ids = deLaEmpresa.Select(c => c.Id).ToList();
        var envios = await db.Envios.AsNoTracking().Where(x => ids.Contains(x.CandidaturaId)).ToListAsync(cancelacion);
        if (ReglasEnvio.AvisoMismaEmpresa(candidatura, deLaEmpresa, envios, reloj.AhoraUtc) is { } aviso) avisos.Add(aviso);
        if (opciones.SoloACuentaConectada && e.PuedeConfirmar) avisos.Add(AvisoSoloACuentaConectada);

        var guardados = e.LeerAdjuntos();
        var idsAdjuntos = guardados.Select(a => a.DocumentoId).ToList();
        // Solo documentos de su candidatura: los adjuntos (por su tipo) y los de su preparación.
        var documentos = await db.Documentos.AsNoTracking()
            .Where(d => d.CandidaturaId == e.CandidaturaId && (d.PreparacionId == e.PreparacionId || idsAdjuntos.Contains(d.Id)))
            .ToListAsync(cancelacion);
        var adjuntos = guardados.Select(a => new AdjuntoEnvioDto(a.DocumentoId, a.Nombre, a.Bytes,
            Tipo(documentos.FirstOrDefault(d => d.Id == a.DocumentoId)))).ToList();
        // Si la preparación del envío fuera de otra candidatura, no se ofrece ninguno.
        var semana = await db.Preparaciones.AsNoTracking().Where(p => p.Id == e.PreparacionId && p.CandidaturaId == e.CandidaturaId)
            .Select(p => p.CarpetaSemana).FirstOrDefaultAsync(cancelacion);
        var disponibles = semana is null ? [] : LectorAdjuntos.Disponibles(e.CandidaturaId, e.PreparacionId, documentos)
            .Where(d => ResumenEnvio.EsNombrePdf(d.NombreArchivo))
            .Select(d => adjuntos.FirstOrDefault(a => a.DocumentoId == d.Id)
                         ?? new AdjuntoEnvioDto(d.Id, d.NombreArchivo, lector.Tamano(d, semana) ?? 0, Tipo(d)))
            .ToList();

        return new EnvioDto(e.Id, e.CandidaturaId, e.PreparacionId, e.Canal, e.Modo, e.Estado,
            e.Destino, e.Asunto, e.Cuerpo, adjuntos, disponibles, e.HashResumen, avisos, e.Error, e.CuentaRemitente.Length == 0 ? null : e.CuentaRemitente,
            e.FechaAlta, e.FechaEstado, e.ConfirmadoEn, e.FechaEnvio, e.TextoConfirmacion,
            e.PuedeEditar, e.PuedeConfirmar, e.PuedeCancelar, e.PuedeMarcarEnviada);
    }
}
