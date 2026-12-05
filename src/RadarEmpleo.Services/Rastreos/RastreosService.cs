using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Rastreos;

/// <summary>
/// Bandeja de rastreos: leer los informes de Curriculum (las secciones «## Rastreo …» del registro y
/// <c>rastreos\rastreo_*.md</c>), listarlos y pasar una oferta al tablero o dejarla de lado. Los archivos
/// solo se leen. Volver a escanear es seguro: un informe que no ha cambiado (mismo hash) no se toca, en uno
/// que ha crecido solo se añaden las ofertas nuevas, y nunca se borra nada ni se cambia el estado de una
/// oferta. Cada oferta se guarda una sola vez aunque salga en varios rastreos (por su enlace). La única que cambia de
/// rastreo es la que la app apartó porque su rastreo no terminó bien: si vuelve a salir en otro informe, pasa a ese.
/// </summary>
public sealed class RastreosService
{
    // Estático: una sola escritura de rastreos a la vez en toda la API. Un doble clic en «Pasar al tablero»
    // o dos pestañas escaneando a la vez no crean dos candidaturas ni chocan con los índices únicos.
    private static readonly SemaphoreSlim Cerrojo = new(1, 1);

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly ILectorCurriculum _lector;
    private readonly RutasCurriculum _rutas;
    private readonly CandidaturasService _candidaturas;
    private readonly IClock _reloj;

    public RastreosService(IDbContextFactory<AppDbContext> factory, ILectorCurriculum lector, RutasCurriculum rutas,
        CandidaturasService candidaturas, IClock reloj)
    {
        _factory = factory;
        _lector = lector;
        _rutas = rutas;
        _candidaturas = candidaturas;
        _reloj = reloj;
    }

    /// <summary>Los rastreos, del más reciente al más antiguo (los del mismo día, el último leído primero).</summary>
    public async Task<List<RastreoResumenDto>> ListarAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Rastreos.AsNoTracking()
            .OrderByDescending(r => r.Fecha).ThenByDescending(r => r.Id)
            .Select(r => new RastreoResumenDto(
                r.Id, r.Fecha, r.Titulo, r.Origen,
                r.Ofertas.Count,
                r.Ofertas.Count(o => o.Estado == EstadoOfertaRastreo.Pendiente
                                     || (o.Estado == EstadoOfertaRastreo.Convertida && o.CandidaturaId == null)),
                r.FechaEscaneo))
            .ToListAsync();
    }

    /// <summary>El rastreo con su informe y sus ofertas en el orden del informe; null si no existe.</summary>
    public async Task<RastreoDetalleDto?> ObtenerAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var rastreo = await db.Rastreos.AsNoTracking().Include(r => r.Ofertas).FirstOrDefaultAsync(r => r.Id == id);
        if (rastreo is null) return null;

        var ofertas = rastreo.Ofertas.OrderBy(o => o.Linea).ThenBy(o => o.Id).Select(ADto).ToList();
        return new RastreoDetalleDto(rastreo.Id, rastreo.Fecha, rastreo.Titulo, rastreo.Origen, ofertas.Count,
            ofertas.Count(o => o.Estado == EstadoOfertaRastreo.Pendiente), rastreo.FechaEscaneo,
            rastreo.RutaInforme, rastreo.TextoInforme, ofertas);
    }

    /// <summary>
    /// Lee los informes y guarda lo nuevo. Las ofertas cuyo enlace ya está en el tablero se crean como
    /// convertidas (enlazadas a su candidatura) y las que el informe da por descartadas, como ignoradas. Lo
    /// que no se puede leer (un registro que no se abre, un <c>.json</c>, una sección sin fecha) se cuenta en
    /// los avisos y no impide leer lo demás.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Falta la carpeta Curriculum.</exception>
    public async Task<ResultadoEscaneoDto> EscanearAsync()
    {
        if (!_rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);

        var hoy = DateOnly.FromDateTime(Fechas.UtcAMadrid(_reloj.AhoraUtc));
        var leidos = new List<RastreoLeido>();
        var avisos = new List<string>();

        try
        {
            var leido = await _lector.LeerRegistroConFechaAsync();
            // El año de los «DD/MM» se calcula desde la última modificación del registro y no desde hoy:
            // así la misma sección no cambia de año por escanear otro día. Nunca desde una fecha futura.
            var modificado = DateOnly.FromDateTime(Fechas.UtcAMadrid(leido.FechaModificacion));
            var registro = AnalizadorRastreo.AnalizarRegistro(leido.Texto, modificado < hoy ? modificado : hoy);
            leidos.AddRange(registro.Rastreos);
            avisos.AddRange(registro.Avisos);
        }
        catch (ReglaNegocioException error)
        {
            // Sin registro (o sin poder abrirlo) aún se pueden leer los informes de la tarea de los lunes.
            avisos.Add(error.Message);
        }

        var informes = await _lector.LeerInformesRastreoAsync();
        var fechas = new Dictionary<string, DateTime?>(StringComparer.Ordinal);
        foreach (var informe in informes.Informes)
        {
            fechas[informe.RutaRelativa] = informe.FechaModificacion;
            if (!ReglasInformeRastreo.CabeEnElTamano(informe.Texto))
            {
                // Un informe así no es un informe de rastreo: ni se analiza ni se guarda.
                avisos.Add($"No se ha leído «{Nombre(informe.RutaRelativa)}» porque ocupa más de {ReglasInformeRastreo.TamanoMaximoBytes / 1024} KB.");
                continue;
            }
            var analisis = AnalizadorRastreo.AnalizarInforme(informe.RutaRelativa, informe.Texto);
            leidos.AddRange(analisis.Rastreos);
            avisos.AddRange(analisis.Avisos);
        }
        avisos.AddRange(informes.Json.Select(r => $"La app todavía no sabe leer «{Nombre(r)}»: se ha dejado sin leer."));
        avisos.AddRange(informes.NoLeidos.Select(r => $"No se ha podido abrir «{Nombre(r)}». Vuelve a buscar en un momento."));
        avisos.AddRange(informes.NoUtf8.Select(r => $"No se ha leído «{Nombre(r)}» porque no está guardado en UTF-8: guárdalo con esa codificación y vuelve a buscar."));

        await Cerrojo.WaitAsync();
        try
        {
            return await GuardarAsync(leidos, avisos, fechas);
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    /// <summary>
    /// Deja el rastreo de <paramref name="clave"/> («rastreos/rastreo_2026-11-09_2.md») como lanzado desde la app por
    /// la ejecución <paramref name="ejecucionId"/>. La clave puede venir con «\» («rastreos\rastreo_…»); las mayúsculas
    /// tienen que ser las del archivo. Se llama después de <see cref="EscanearAsync"/>; los escaneos siguientes no le
    /// cambian el origen. Devuelve null si ese rastreo no está guardado.
    /// </summary>
    /// <exception cref="ReglaNegocioException">La ejecución no existe (se ha borrado): no se cambia nada.</exception>
    public async Task<RastreoDeLaAppDto?> MarcarDeLaAppAsync(string clave, int ejecucionId)
    {
        await Cerrojo.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            if (await MarcarAsync(db, clave, ejecucionId) is not { } rastreo) return null;
            await db.SaveChangesAsync();
            return new RastreoDeLaAppDto(rastreo.Id, await db.OfertasRastreo.CountAsync(o => o.RastreoId == rastreo.Id));
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    /// <summary>
    /// Como <see cref="MarcarDeLaAppAsync"/> y, <b>en la misma toma del cerrojo</b>, deja de lado («No me interesa») las
    /// ofertas pendientes de ese rastreo que no se dan por buenas (<see cref="ReglasInformeRastreo.MotivoParaApartar"/>):
    /// las de un enlace de fuera de los portales y las que no están en <paramref name="enlacesDeLaSalida"/>; con null (la
    /// ejecución no ha dejado una salida que valga), todas. Cada una queda con su <see cref="OfertaRastreo.MotivoApartada"/>.
    /// Decide sobre las ofertas guardadas, no sobre el texto del informe: así un «Buscar» a la vez, o un informe que
    /// cambia justo después, no dejan ninguna sin mirar. No se borran: siguen en el informe y se pueden pasar al tablero.
    /// Las que ya están en el tablero, y las que dejó de lado Eduardo o el propio informe, no se tocan.
    /// </summary>
    /// <exception cref="ReglaNegocioException">La ejecución no existe (se ha borrado): no se cambia nada.</exception>
    public async Task<RastreoRevisadoDto?> MarcarDeLaAppYApartarAsync(string clave, int ejecucionId, IReadOnlyCollection<string>? enlacesDeLaSalida)
    {
        await Cerrojo.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            if (await MarcarAsync(db, clave, ejecucionId) is not { } rastreo) return null;

            var ofertas = await db.OfertasRastreo.Where(o => o.RastreoId == rastreo.Id).ToListAsync();
            var deLaSalida = enlacesDeLaSalida is null ? null : ReglasInformeRastreo.ParaCruzar(enlacesDeLaSalida);
            var ahora = _reloj.AhoraUtc;
            foreach (var oferta in ofertas)
            {
                var motivo = DominiosRastreo.EnlaceConDatos(oferta.Enlace) ? MotivoEnlaceConDatos
                    : ReglasInformeRastreo.MotivoParaApartar(oferta.Enlace, deLaSalida);
                if (motivo is not null) oferta.Apartar(motivo, ahora);
            }
            await db.SaveChangesAsync();
            // Se cuentan las que la app tiene apartadas, también las que nacieron así en un «Buscar» a mitad del rastreo.
            // Las de un enlace con datos van con las de fuera: las dos son por el enlace.
            var apartadas = ofertas.Where(o => o.Estado == EstadoOfertaRastreo.Ignorada && o.MotivoApartada is not null).ToList();
            var porEnlace = apartadas.Count(o => o.MotivoApartada is ReglasInformeRastreo.MotivoEnlaceDeFuera or MotivoEnlaceConDatos);
            return new RastreoRevisadoDto(rastreo.Id, ofertas.Count(o => o.Estado == EstadoOfertaRastreo.Pendiente),
                porEnlace, apartadas.Count - porEnlace);
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    /// <summary>Pone el origen App y la ejecución, sin guardar todavía. Null si ese rastreo no está.</summary>
    private static async Task<Rastreo?> MarcarAsync(AppDbContext db, string clave, int ejecucionId)
    {
        clave = clave.Replace('\\', '/');
        var rastreo = await db.Rastreos.FirstOrDefaultAsync(r => r.Clave == clave);
        if (rastreo is null) return null;
        if (!await db.EjecucionesAgente.AnyAsync(e => e.Id == ejecucionId))
            throw new ReglaNegocioException("La ejecución de este rastreo ya no existe: no se ha marcado como lanzado desde la app.");

        rastreo.Origen = OrigenRastreo.App;
        rastreo.EjecucionAgenteId = ejecucionId;
        return rastreo;
    }

    /// <summary>
    /// «Pasar al tablero»: crea la candidatura en Detectada con los datos de la oferta (origen Rastreo, con
    /// su enlace, encaje, pega, el texto de la línea como análisis y la fecha del rastreo como fecha de
    /// detección) y la enlaza. Si ya hay una candidatura con ese enlace, la enlaza sin crear otra
    /// (<see cref="ResultadoDeteccionDto.YaExistia"/>). Vale desde Pendiente y desde Ignorada, y repetirlo no
    /// crea nada más. Devuelve null si la oferta no existe.
    /// </summary>
    public async Task<ResultadoDeteccionDto?> DetectarAsync(int ofertaId)
    {
        await Cerrojo.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var oferta = await db.OfertasRastreo.Include(o => o.Rastreo).FirstOrDefaultAsync(o => o.Id == ofertaId);
            if (oferta is null) return null;

            // Si se borra la candidatura, la BD deja CandidaturaId en null: con él puesto, la candidatura existe.
            if (oferta is { Estado: EstadoOfertaRastreo.Convertida, CandidaturaId: { } enlazada })
                return new ResultadoDeteccionDto(ADto(oferta), enlazada, YaExistia: true);

            var enElTablero = await EnlacesDelTableroAsync(db);
            int? existente = Enlaces.ParaComparar(oferta.Enlace) is { } clave && enElTablero.TryGetValue(clave, out var id)
                ? id
                : null;
            var candidaturaId = existente ?? (await _candidaturas.CrearAsync(DatosCandidatura(oferta), Origen.Rastreo)).Id;

            oferta.Convertir(candidaturaId, _reloj.AhoraUtc);
            await db.SaveChangesAsync();
            return new ResultadoDeteccionDto(ADto(oferta), candidaturaId, YaExistia: existente is not null);
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    /// <summary>«No me interesa». Devuelve null si la oferta no existe.</summary>
    /// <exception cref="ReglaNegocioException">La oferta ya está en el tablero (409).</exception>
    public async Task<OfertaRastreoDto?> IgnorarAsync(int ofertaId)
    {
        await Cerrojo.WaitAsync();
        try
        {
            await using var db = await _factory.CreateDbContextAsync();
            var oferta = await db.OfertasRastreo.FirstOrDefaultAsync(o => o.Id == ofertaId);
            if (oferta is null) return null;

            oferta.Ignorar(_reloj.AhoraUtc);
            await db.SaveChangesAsync();
            return ADto(oferta);
        }
        finally
        {
            Cerrojo.Release();
        }
    }

    // ---------------------------------------------------------------- auxiliares

    /// <summary>
    /// El rastreo ya guardado que corresponde a <paramref name="leido"/>: por su clave; si es una sección del
    /// registro guardada con la clave de antes (sin la fecha), por esa, y entonces pasa a la nueva; y si no,
    /// uno del registro con el mismo título y el mismo texto (una sección que no ha cambiado aunque su
    /// «DD/MM» caiga ahora en otro año). Null si es nuevo.
    /// </summary>
    private static Rastreo? YaGuardado(RastreoLeido leido, Dictionary<string, Rastreo> existentes, List<Rastreo> delRegistro)
    {
        if (existentes.TryGetValue(leido.Clave, out var rastreo)) return rastreo;
        if (leido.Origen != OrigenRastreo.Registro) return null;

        if (leido.ClaveAnterior is { } anterior && existentes.Remove(anterior, out var antiguo))
        {
            antiguo.Clave = leido.Clave;
            existentes[leido.Clave] = antiguo;
            return antiguo;
        }
        return delRegistro.FirstOrDefault(r => r.Hash == leido.Hash && r.Titulo == leido.Titulo);
    }

    /// <param name="fechas">La última modificación de cada informe de <c>rastreos\</c>, por su ruta.</param>
    private async Task<ResultadoEscaneoDto> GuardarAsync(List<RastreoLeido> leidos, List<string> avisos, Dictionary<string, DateTime?> fechas)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var ahora = _reloj.AhoraUtc;
        var existentes = await db.Rastreos.ToDictionaryAsync(r => r.Clave, StringComparer.Ordinal);
        var delRegistro = existentes.Values.Where(r => r.Origen == OrigenRastreo.Registro).ToList();
        var enlaces = (await db.OfertasRastreo.Select(o => o.Enlace).ToListAsync())
            .Select(Enlaces.ParaComparar).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var enElTablero = await EnlacesDelTableroAsync(db);

        var deLaApp = await InformesDeLaAppAsync(db);
        // Las que la app apartó porque su rastreo no terminó bien: nadie las ha comprobado, así que no «se quedan donde
        // salieron primero». Si vuelven a salir en otro informe (el reintento que sí acaba bien), pasan a ese.
        var sinComprobar = new Dictionary<string, OfertaRastreo>(StringComparer.Ordinal);
        foreach (var apartada in await db.OfertasRastreo
                     .Where(o => o.Estado == EstadoOfertaRastreo.Ignorada && o.MotivoApartada == ReglasInformeRastreo.MotivoRastreoSinTerminar)
                     .OrderBy(o => o.Id).ToListAsync())
        {
            if (Enlaces.ParaComparar(apartada.Enlace) is { } suClave) sinComprobar.TryAdd(suClave, apartada);
        }

        int nuevos = 0, actualizados = 0, ofertasNuevas = 0, yaEnElTablero = 0;
        foreach (var leido in leidos)
        {
            // El informe que la app dejó escribir a una ejecución, haya acabado como haya acabado. Tiene que haberse
            // modificado mientras corría: uno con el mismo nombre que ha puesto otro después es un informe normal.
            (int Id, bool Fallida)? ejecucion = leido.Origen != OrigenRastreo.Registro
                && deLaApp.TryGetValue(Nombre(leido.RutaInforme), out var encontrada)
                && ReglasInformeRastreo.EsDeLaEjecucion(fechas.GetValueOrDefault(leido.RutaInforme), encontrada.Inicio, encontrada.Fin, ahora)
                    ? (encontrada.Id, encontrada.Fallida)
                    : null;
            if (YaGuardado(leido, existentes, delRegistro) is { } rastreo)
            {
                if (rastreo.Hash == leido.Hash) continue;
                // La fecha no se toca: la de un «DD/MM» depende del día en que se lee.
                rastreo.Titulo = leido.Titulo;
                rastreo.TextoInforme = leido.Texto;
                rastreo.Hash = leido.Hash;
                rastreo.FechaEscaneo = ahora;
                actualizados++;
            }
            else
            {
                rastreo = new Rastreo
                {
                    Clave = leido.Clave,
                    Origen = leido.Origen,
                    Titulo = leido.Titulo,
                    Fecha = leido.Fecha,
                    RutaInforme = leido.RutaInforme,
                    Hash = leido.Hash,
                    TextoInforme = leido.Texto,
                    FechaEscaneo = ahora
                };
                if (ejecucion is { } suya)
                {
                    rastreo.Origen = OrigenRastreo.App;
                    rastreo.EjecucionAgenteId = suya.Id;
                }
                db.Rastreos.Add(rastreo);
                existentes[leido.Clave] = rastreo;
                nuevos++;
            }

            foreach (var leida in leido.Ofertas)
            {
                if (Enlaces.ParaComparar(leida.Enlace) is not { } clave) continue;

                OfertaRastreo oferta;
                if (enlaces.Add(clave))
                {
                    oferta = new OfertaRastreo { Enlace = leida.Enlace };
                    rastreo.Ofertas.Add(oferta);
                }
                // La misma oferta en otro rastreo (o dos veces en este) ya está: se queda donde salió primero. Salvo la que
                // estaba apartada sin comprobar en otro rastreo: se trae a este, como si fuera nueva.
                else if (sinComprobar.TryGetValue(clave, out var apartada) && (rastreo.Id == 0 || apartada.RastreoId != rastreo.Id))
                {
                    sinComprobar.Remove(clave);
                    oferta = apartada;
                    oferta.Rastreo = rastreo;
                    oferta.CandidaturaId = null;
                    oferta.MotivoApartada = null;
                }
                else continue;

                oferta.Linea = leida.Linea;
                oferta.TextoOriginal = leida.TextoOriginal;
                oferta.Empresa = leida.Empresa;
                oferta.Puesto = leida.Puesto;
                oferta.Enlace = leida.Enlace;
                oferta.Encaje = leida.Encaje;
                oferta.Pega = leida.Pega;
                oferta.Estado = leida.Ignorada ? EstadoOfertaRastreo.Ignorada : EstadoOfertaRastreo.Pendiente;
                oferta.FechaEstado = ahora;
                if (MotivoAlNacer(leida.Enlace, rastreo, ejecucion?.Fallida) is { } motivo) oferta.Apartar(motivo, ahora);
                if (enElTablero.TryGetValue(clave, out var candidaturaId))
                {
                    oferta.Convertir(candidaturaId, ahora);
                    yaEnElTablero++;
                }
                ofertasNuevas++;
            }
        }

        await db.SaveChangesAsync();
        return new ResultadoEscaneoDto(nuevos, actualizados, ofertasNuevas, yaEnElTablero,
            leidos.Sum(l => l.LineasSinLeer), avisos);
    }

    /// <summary>
    /// Lo que se le dice a Eduardo de una oferta apartada porque su enlace, aunque es de un portal de la lista, lleva datos
    /// de más tras la «?» o la «#» (<see cref="DominiosRastreo.EnlaceConDatos"/>): no se quitan, se avisa.
    /// </summary>
    public const string MotivoEnlaceConDatos = "El enlace lleva datos de más en la dirección (tras «?» o «#»): ábrelo con cuidado.";

    /// <summary>
    /// Por qué una oferta nueva de un informe de la app nace dejada de lado, o null si nace pendiente: su enlace no es de un
    /// portal de la lista (<see cref="DominiosRastreo.EsDeLaLista"/>: es la vía para sacar datos al hacer clic) o lo es pero
    /// lleva datos de más (<see cref="DominiosRastreo.EnlaceConDatos"/>), o su
    /// ejecución no acabó bien (nadie ha validado lo que trae). Las de la tarea de los lunes y las del registro no se
    /// filtran: ahí los enlaces de LinkedIn y de otras webs son lo normal.
    /// </summary>
    private static string? MotivoAlNacer(string enlace, Rastreo rastreo, bool? ejecucionFallida) =>
        rastreo.Origen != OrigenRastreo.App && ejecucionFallida is null ? null
        : !DominiosRastreo.EsDeLaLista(enlace) ? ReglasInformeRastreo.MotivoEnlaceDeFuera
        : DominiosRastreo.EnlaceConDatos(enlace) ? MotivoEnlaceConDatos
        : ejecucionFallida == true ? ReglasInformeRastreo.MotivoRastreoSinTerminar
        : null;

    /// <summary>
    /// Los informes que la app ha dejado escribir, por su nombre (<see cref="NombreInformeRastreo.DeParametros"/>), con su
    /// ejecución, si ha terminado sin acabar bien y cuándo corrió. Si dos ejecuciones tuvieron el mismo nombre (la primera
    /// no dejó el archivo), la última. Que el archivo sea de verdad suyo lo dice <see cref="ReglasInformeRastreo.EsDeLaEjecucion"/>.
    /// </summary>
    private static async Task<Dictionary<string, (int Id, bool Fallida, DateTime? Inicio, DateTime? Fin)>> InformesDeLaAppAsync(AppDbContext db)
    {
        var ejecuciones = await db.EjecucionesAgente.AsNoTracking()
            .Where(e => e.Tarea == TareaAgente.Rastreo)
            .OrderBy(e => e.Id)
            .Select(e => new { e.Id, e.ParametrosJson, e.Estado, e.Inicio, e.Fin })
            .ToListAsync();

        var porNombre = new Dictionary<string, (int Id, bool Fallida, DateTime? Inicio, DateTime? Fin)>(StringComparer.OrdinalIgnoreCase);
        foreach (var ejecucion in ejecuciones)
        {
            if (NombreInformeRastreo.DeParametros(ejecucion.ParametrosJson) is { } nombre)
                porNombre[nombre] = (ejecucion.Id, ejecucion.Estado is EstadoEjecucion.Error or EstadoEjecucion.Cancelada, ejecucion.Inicio, ejecucion.Fin);
        }
        return porNombre;
    }

    /// <summary>Candidaturas del tablero por enlace (<see cref="Enlaces.ParaComparar"/>); con dos iguales, la más antigua.</summary>
    private static async Task<Dictionary<string, int>> EnlacesDelTableroAsync(AppDbContext db)
    {
        var filas = await db.Candidaturas.AsNoTracking()
            .Where(c => c.Enlace != null)
            .OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.Enlace })
            .ToListAsync();

        var porEnlace = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var fila in filas)
        {
            if (Enlaces.ParaComparar(fila.Enlace) is { } clave) porEnlace.TryAdd(clave, fila.Id);
        }
        return porEnlace;
    }

    private static GuardarCandidaturaRequest DatosCandidatura(OfertaRastreo oferta) => new(
        oferta.Empresa,
        oferta.Puesto,
        oferta.Enlace,
        Encaje: oferta.Encaje,
        Pega: oferta.Pega,
        // El texto de una oferta no tiene tope y el análisis de una ficha sí: va el principio (entero sigue en el rastreo).
        Analisis: Textos.Recortar(AnalizadorRastreo.TextoPlano(oferta.TextoOriginal), GuardarCandidaturaRequest.LargoAnalisis),
        FechaDeteccion: Fechas.MedianocheMadridEnUtc(oferta.Rastreo.Fecha.ToDateTime(TimeOnly.MinValue)));

    private static OfertaRastreoDto ADto(OfertaRastreo o) => new(
        o.Id, o.RastreoId, o.Linea, o.Empresa, o.Puesto, o.Enlace, o.Encaje, o.Pega,
        OfertaRastreo.EstadoVisible(o.Estado, o.CandidaturaId), o.CandidaturaId, o.FechaEstado, o.TextoOriginal,
        o.Estado == EstadoOfertaRastreo.Ignorada ? o.MotivoApartada : null);

    private static string Nombre(string rutaRelativa) => rutaRelativa[(rutaRelativa.LastIndexOf('/') + 1)..];
}
