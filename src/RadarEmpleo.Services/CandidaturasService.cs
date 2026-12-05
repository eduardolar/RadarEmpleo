using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Services.Ofertas;

namespace RadarEmpleo.Services;

/// <summary>
/// Candidaturas: listado con filtros, ficha, alta, edición, borrado, cambio de estado y notas.
/// Cada operación abre su propio contexto con la factory. Los métodos que buscan por id
/// devuelven null (o false) si no existe, y el controlador lo traduce a 404. Los datos inválidos
/// lanzan <see cref="ValidacionException"/> (400 en la API) y las reglas de negocio incumplidas,
/// <see cref="ReglaNegocioException"/> (409). Lo que sale en el radar se exporta después de guardar;
/// las notas no salen en él.
/// </summary>
public class CandidaturasService
{
    /// <summary>El 409 de «otra pestaña»: también salta si un análisis de Claude la cambia mientras se edita la ficha.</summary>
    public const string MensajeCambiadaEnOtraPestana =
        "Esta candidatura acaba de cambiar en otra pestaña o con un análisis de Claude. Recarga la página para ver cómo ha quedado.";

    /// <summary>El análisis de Claude no se ha podido guardar: la candidatura ha cambiado dos veces seguidas mientras se guardaba.</summary>
    public const string MensajeAnalisisConChoque =
        "La candidatura ha cambiado mientras se guardaba el análisis y no se ha guardado. Vuelve a analizarla.";

    public const string MensajeAnalisisLargo = "El análisis no puede tener más de 20000 caracteres.";

    /// <summary>
    /// De uno en uno, como Detectar en los rastreos: el servicio es scoped, así que el cerrojo es estático.
    /// Deshacer es raro y rápido; no merece uno por candidatura.
    /// </summary>
    private static readonly SemaphoreSlim CerrojoDeshacer = new(1, 1);

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly IClock _reloj;
    private readonly IExportadorRadar _exportador;
    private readonly RutasCurriculum? _rutas;
    private readonly LimitesDemo _limites;

    /// <param name="rutas">Carpeta Curriculum, para decir en la ficha si cada documento sigue en su sitio.
    /// Sin ella, todos salen como no encontrados.</param>
    /// <param name="limites">Los topes de filas de la demo; sin ellos, ninguno.</param>
    public CandidaturasService(IDbContextFactory<AppDbContext> factory, IClock reloj, IExportadorRadar exportador,
        RutasCurriculum? rutas = null, LimitesDemo? limites = null)
    {
        _factory = factory;
        _reloj = reloj;
        _exportador = exportador;
        _rutas = rutas;
        _limites = limites ?? LimitesDemo.Ninguno;
    }

    /// <summary>
    /// Listado ordenado por último cambio (más reciente primero). Estado y fecha se filtran en SQL;
    /// el texto se filtra en memoria con <see cref="TextoComparable"/> para ignorar las tildes, que
    /// el LIKE de SQLite no sabe ignorar (el volumen es de cientos de filas, no de millones).
    /// </summary>
    public async Task<List<CandidaturaResumenDto>> ListarAsync(FiltroCandidaturas? filtro = null)
    {
        filtro ??= new FiltroCandidaturas();
        // En la query string ASP.NET acepta «?estado=99» como número: aquí se rechaza.
        if (filtro.Estado is { } estadoFiltro)
            ValidacionException.ExigirDefinido(estadoFiltro, "estado");

        await using var db = await _factory.CreateDbContextAsync();

        var consulta = db.Candidaturas.AsNoTracking().Include(c => c.Empresa).AsQueryable();
        if (filtro.Estado is { } estado)
            consulta = consulta.Where(c => c.Estado == estado);
        if (filtro.Desde is { } desde)
        {
            var desdeUtc = InicioFiltroDesde(desde);
            consulta = consulta.Where(c => c.FechaDeteccion >= desdeUtc);
        }

        var lista = await consulta.OrderByDescending(c => c.FechaUltimoCambio).ThenByDescending(c => c.Id).ToListAsync();

        var texto = TextoComparable.Normalizar(filtro.Texto);
        if (texto.Length > 0)
        {
            lista = lista.Where(c =>
                TextoComparable.Contiene(c.Puesto, texto) ||
                TextoComparable.Contiene(c.Empresa.Nombre, texto) ||
                TextoComparable.Contiene(c.Ubicacion, texto) ||
                TextoComparable.Contiene(c.Portal, texto) ||
                TextoComparable.Contiene(c.Pega, texto)).ToList();
        }

        return lista.Select(AResumen).ToList();
    }

    /// <summary>Ficha completa con historial, notas, recordatorios y documentos; null si no existe.</summary>
    public async Task<CandidaturaDetalleDto?> ObtenerAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var candidatura = await CargarCompletaAsync(db, id, seguimiento: false);
        return candidatura is null ? null : await DetalleAsync(db, candidatura);
    }

    /// <summary>
    /// Alta en «Detectada». La empresa se reutiliza si ya existe una con el mismo nombre
    /// normalizado (minúsculas, sin tildes, sin S.L./S.A.); si no, se crea.
    /// </summary>
    /// <param name="origen">Lo pone quien llama (el controlador según el canal, o un servicio), nunca el cuerpo de la petición.</param>
    public async Task<CandidaturaDetalleDto> CrearAsync(GuardarCandidaturaRequest datos, Origen origen = Origen.Manual)
    {
        var puesto = Obligatorio(datos.Puesto, "El puesto es obligatorio.", "puesto");
        ValidarEnums(datos);
        ValidarAnalisis(datos, anterior: null);
        ValidacionException.ExigirDefinido(origen, "origen");
        await using var db = await _factory.CreateDbContextAsync();
        await _limites.ExigirCandidaturaNuevaAsync(db);

        var empresa = await EmpresaAsync(db, datos.Empresa);
        var ahora = _reloj.AhoraUtc;
        var candidatura = Candidatura.Nueva(empresa, puesto, ahora, origen,
            datos.FechaDeteccion is { } f ? Fechas.AUtc(f) : null);
        CopiarDatos(datos, candidatura);

        db.Candidaturas.Add(candidatura);
        await EmpresasService.GuardarReutilizandoEmpresasAsync(db);
        await _exportador.ExportarAsync();

        // La entidad recién guardada ya tiene todo lo que pinta la ficha (sin abrir otro contexto) y aún no tiene análisis.
        return ADetalle(candidatura, ofertaLeida: null);
    }

    /// <summary>
    /// Edita los datos (no el estado). Si cambia el nombre de la empresa, se resuelve de nuevo
    /// (reutilizar o crear). Devuelve null si no existe. Con <see cref="GuardarCandidaturaRequest.FechaUltimoCambioLeida"/>,
    /// se compara con la de la BD antes de tocar nada: si ya no es la misma, lanza <see cref="ReglaNegocioException"/>
    /// con <see cref="MensajeCambiadaEnOtraPestana"/> (409) y no se guarda nada, ni siquiera una empresa nueva. Si el
    /// enlace pasa a ser el de otra oferta (<see cref="Enlaces.MismaOferta"/>), se borra el texto de la oferta pegado
    /// (<see cref="Candidatura.TextoOferta"/>): era el de la otra.
    /// </summary>
    public async Task<CandidaturaDetalleDto?> EditarAsync(int id, GuardarCandidaturaRequest datos)
    {
        var puesto = Obligatorio(datos.Puesto, "El puesto es obligatorio.", "puesto");
        ValidarEnums(datos);
        await using var db = await _factory.CreateDbContextAsync();

        var candidatura = await CargarCompletaAsync(db, id, seguimiento: true);
        if (candidatura is null) return null;

        // Cambiada desde que se abrió el formulario: no se sigue (tampoco se crea la empresa). Si cambia
        // entre esta lectura y el guardado, ya lo para el token de concurrencia.
        if (datos.FechaUltimoCambioLeida is { } leida && Fechas.AUtc(leida) != candidatura.FechaUltimoCambio)
            throw new ReglaNegocioException(MensajeCambiadaEnOtraPestana);

        ValidarAnalisis(datos, candidatura.Analisis);

        if (NombresEmpresa.Normalizar(datos.Empresa) != candidatura.Empresa.NombreNormalizado)
            candidatura.Empresa = await EmpresaAsync(db, datos.Empresa);

        candidatura.Puesto = puesto;
        var enlaceAnterior = candidatura.Enlace;
        CopiarDatos(datos, candidatura);
        // El texto pegado es el de la oferta del enlace: con otra oferta ya no vale (con la misma escrita de otra forma, sí).
        if (!Enlaces.MismaOferta(enlaceAnterior, candidatura.Enlace)) candidatura.TextoOferta = null;
        if (datos.FechaDeteccion is { } f) candidatura.FechaDeteccion = Fechas.AUtc(f);
        // Solo la última modificación: FechaEstado (los «días en el estado») no se toca al editar.
        candidatura.FechaUltimoCambio = _reloj.AhoraUtc;

        await EmpresasService.GuardarReutilizandoEmpresasAsync(db);
        await _exportador.ExportarAsync();
        return await DetalleAsync(db, candidatura);
    }

    /// <summary>La empresa de ese nombre, o una nueva si cabe en los topes de la demo (<see cref="EmpresasService.ObtenerOCrearAsync"/>).</summary>
    private async Task<Empresa> EmpresaAsync(AppDbContext db, string? nombre)
    {
        var empresa = await EmpresasService.ObtenerOCrearAsync(db, nombre);
        if (db.Entry(empresa).State == EntityState.Added) await _limites.ExigirEmpresaNuevaAsync(db);
        return empresa;
    }

    /// <summary>
    /// Guarda el texto de la oferta pegado en la ficha (<see cref="GuardarTextoOfertaRequest"/>), normalizado con
    /// <see cref="TextoOfertaPegado.Normalizar"/> (si pasa del tope, <see cref="ValidacionException"/>); vacío, lo borra. Como al editar, con
    /// <see cref="GuardarTextoOfertaRequest.FechaUltimoCambioLeida"/> no pisa lo de otra pestaña o un análisis de Claude (409)
    /// y cambia <see cref="Candidatura.FechaUltimoCambio"/>. No sale en el radar, así que no lo regenera. Null si no existe.
    /// </summary>
    public async Task<CandidaturaDetalleDto?> GuardarTextoOfertaAsync(int id, GuardarTextoOfertaRequest peticion)
    {
        var texto = TextoOfertaPegado.Normalizar(peticion.TextoOferta);
        await using var db = await _factory.CreateDbContextAsync();
        var candidatura = await CargarCompletaAsync(db, id, seguimiento: true);
        if (candidatura is null) return null;
        if (peticion.FechaUltimoCambioLeida is { } leida && Fechas.AUtc(leida) != candidatura.FechaUltimoCambio)
            throw new ReglaNegocioException(MensajeCambiadaEnOtraPestana);

        candidatura.TextoOferta = texto;
        candidatura.FechaUltimoCambio = _reloj.AhoraUtc;
        await db.SaveChangesAsync();
        return await DetalleAsync(db, candidatura);
    }

    /// <summary>
    /// Borra la candidatura con su historial, notas y recordatorios (cascada). La empresa se queda.
    /// Devuelve false si no existe, también si otra petición la acaba de borrar. Si otra la acaba de
    /// cambiar, sigue saltando el control de concurrencia (409): lo que se iba a borrar ya no es lo que se vio.
    /// </summary>
    public async Task<bool> BorrarAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var candidatura = await db.Candidaturas.FirstOrDefaultAsync(c => c.Id == id);
        if (candidatura is null) return false;

        db.Candidaturas.Remove(candidatura);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await using var otra = await _factory.CreateDbContextAsync();
            if (await otra.Candidaturas.AnyAsync(c => c.Id == id)) throw;
            return false;
        }
        await _exportador.ExportarAsync();
        return true;
    }

    /// <summary>
    /// Cambia el estado aplicando <see cref="ReglasEstado"/> y los efectos de
    /// <see cref="Candidatura.CambiarEstado"/> (historial, fecha de envío, seguimiento a las 09:00 de
    /// Madrid a +7 días, cierre de seguimientos al pasar a Entrevista u Oferta, descartar, cerrar o reabrir).
    /// No pasa a Enviada con el correo de la app a medias (<see cref="ReglasEnvio.ComprobarPasoAEnviada"/>, 409
    /// <see cref="CodigosEnvio.CorreoEnMarcha"/>); el envío la pasa él mismo, sin este método.
    /// Devuelve la ficha actualizada o null si no existe.
    /// </summary>
    /// <param name="origen">Lo pone quien llama, nunca el cuerpo de la petición.</param>
    public async Task<CandidaturaDetalleDto?> CambiarEstadoAsync(int id, CambiarEstadoRequest peticion, Origen origen = Origen.Manual)
    {
        // La API ya lo exige con [Required]; esto cubre a quien llame al servicio directamente.
        if (peticion.Estado is not { } estado)
            throw new ValidacionException("El estado es obligatorio.", "estado");
        ValidacionException.ExigirDefinido(origen, "origen");

        await using var db = await _factory.CreateDbContextAsync();
        var candidatura = await CargarCompletaAsync(db, id, seguimiento: true);
        if (candidatura is null) return null;
        // Solo si la transición vale: una no permitida da su propio 409, que dice mejor qué pasa.
        if (candidatura.PuedePasarA(estado))
        {
            await _limites.ExigirCambioEstadoNuevoAsync(db, id);
            // Con la hoja de un portal abierta (LoTerminasTu), ese envío se cierra como Enviada en el mismo guardado (D7).
            ReglasEnvio.PasoAEnviada(estado, await db.Envios.Where(e => e.CandidaturaId == id).ToListAsync(), _reloj.AhoraUtc);
        }

        candidatura.CambiarEstado(
            estado,
            _reloj.AhoraUtc,
            origen,
            peticion.MotivoDescarte,
            TextoOpcional(peticion.MotivoDescarteTexto),
            TextoOpcional(peticion.Comentario));

        await db.SaveChangesAsync();
        await _exportador.ExportarAsync();
        return await DetalleAsync(db, candidatura);
    }

    /// <summary>
    /// Deshace el cambio de estado <see cref="DeshacerCambioEstadoRequest.CambioId"/> si sigue siendo el último
    /// y tiene menos de <see cref="ReglasEstado.VentanaDeshacer"/> (<see cref="Candidatura.DeshacerUltimoCambio"/>):
    /// vuelve al estado anterior y borra el apunte del historial y, si lo hubo, el seguimiento que programó.
    /// Si no se puede, lanza <see cref="ReglaNegocioException"/>; si otra petición la cambia entre medias,
    /// salta el control de concurrencia. Los deshacer van de uno en uno (<see cref="CerrojoDeshacer"/>).
    /// Como al cambiar de estado, no vuelve a Enviada con el correo de la app a medias
    /// (<see cref="ReglasEnvio.ComprobarPasoAEnviada"/>, 409 <see cref="CodigosEnvio.CorreoEnMarcha"/>), ni sale de una
    /// Enviada que cerró una solicitud por portal (<see cref="ReglasEnvio.ComprobarDeshacer"/>, 409 <see cref="CodigosEnvio.YaEnviada"/>).
    /// Devuelve la ficha actualizada o null si no existe.
    /// </summary>
    public async Task<CandidaturaDetalleDto?> DeshacerCambioEstadoAsync(int id, DeshacerCambioEstadoRequest peticion)
    {
        // La API ya lo exige con [Required]; esto cubre a quien llame al servicio directamente.
        if (peticion.CambioId is not { } cambioId)
            throw new ValidacionException("Falta el cambio que se quiere deshacer.", "cambioId");

        // Dos «Deshacer» a la vez (doble clic, dos pestañas) no deben deshacer dos pasos: el segundo lee ya
        // el historial sin el apunte y da 409. El token de concurrencia lo cubre igual entre procesos.
        await using var db = await _factory.CreateDbContextAsync();
        Candidatura? candidatura;
        await CerrojoDeshacer.WaitAsync();
        try
        {
            candidatura = await CargarCompletaAsync(db, id, seguimiento: true);
            if (candidatura is null) return null;

            var deshecho = candidatura.DeshacerUltimoCambio(cambioId, _reloj.AhoraUtc);
            // Volver a Enviada tampoco se puede con el correo a medias (antes de guardar nada).
            var envios = await db.Envios.Where(e => e.CandidaturaId == id).ToListAsync();
            // Ni deshacer una Enviada que dejó enviada una solicitud por portal: esa no vuelve atrás.
            ReglasEnvio.ComprobarDeshacer(deshecho.Cambio, envios);
            ReglasEnvio.PasoAEnviada(candidatura.Estado, envios, _reloj.AhoraUtc);
            db.CambiosEstado.Remove(deshecho.Cambio);
            // El recordatorio tiene la clave ajena opcional: sacarlo de la colección solo lo desligaría.
            if (deshecho.SeguimientoQuitado is { } seguimiento) db.Recordatorios.Remove(seguimiento);

            await db.SaveChangesAsync();
            await _exportador.ExportarAsync();
        }
        finally
        {
            CerrojoDeshacer.Release();
        }
        // Lo del último análisis no lo toca el deshacer: se lee ya sin el cerrojo.
        return await DetalleAsync(db, candidatura);
    }

    /// <summary>
    /// Aplica el análisis de AnalizarEncaje (decisión 6 del plan): pone el encaje, la pega y el análisis y, si la pega o el
    /// análisis anteriores no estaban vacíos y cambian, los guarda antes en una nota de origen Agente. Cambia
    /// <see cref="Candidatura.FechaUltimoCambio"/> (el token de concurrencia): si otra petición la cambia entre medias, se
    /// vuelve a leer y se reintenta una vez; si vuelve a chocar, <see cref="MensajeAnalisisConChoque"/> (una regla de negocio,
    /// para que la ejecución termine en Error con su coste real). Después regenera el radar. No guarda nada si la candidatura
    /// ya no existe o si se ha descartado o cerrado mientras Claude trabajaba (se mira en cada intento, con lo que hay en la BD).
    /// Solo lo llama el manejador de la tarea, con la salida ya validada; nunca llega del cuerpo de una petición.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Ha chocado dos veces con otros cambios.</exception>
    public async Task<AnalisisAplicado> AplicarAnalisisAgenteAsync(int id, ResultadoAnalisisEncaje resultado)
    {
        if (resultado.Encaje is not { } encaje || encaje == Encaje.SinValorar || !Enum.IsDefined(encaje))
            throw new ValidacionException("El encaje no es válido.", "encaje");

        for (var intento = 1; ; intento++)
        {
            await using var db = await _factory.CreateDbContextAsync();
            var candidatura = await db.Candidaturas.FirstOrDefaultAsync(c => c.Id == id);
            if (candidatura is null) return AnalisisAplicado.NoExiste;
            if (ReglasEstado.EsFinal(candidatura.Estado)) return AnalisisAplicado.EstadoFinal;

            var ahora = _reloj.AhoraUtc;
            if (NotaAnalisisAnterior(candidatura, resultado, ahora) is { } texto)
                db.Notas.Add(new Nota { CandidaturaId = id, Texto = texto, Fecha = ahora, Origen = Origen.Agente });
            candidatura.Encaje = encaje;
            candidatura.Pega = TextoOpcional(resultado.Pega);
            candidatura.Analisis = TextoOpcional(resultado.Analisis);
            candidatura.FechaUltimoCambio = ahora;
            try
            {
                await db.SaveChangesAsync();
                break;
            }
            catch (DbUpdateConcurrencyException) when (intento == 1)
            {
                // Otra petición la ha cambiado (o borrado) entre medias: se vuelve a leer con lo suyo y se reintenta.
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ReglaNegocioException(MensajeAnalisisConChoque);
            }
        }
        await _exportador.ExportarAsync();
        return AnalisisAplicado.Aplicado;
    }

    /// <summary>«Análisis anterior, sustituido por Claude el 16/11: …», o null si no había nada que perder.</summary>
    private static string? NotaAnalisisAnterior(Candidatura c, ResultadoAnalisisEncaje nuevo, DateTime ahoraUtc)
    {
        var pega = TextoOpcional(c.Pega);
        var analisis = TextoOpcional(c.Analisis);
        if ((pega is null || pega == TextoOpcional(nuevo.Pega)) && (analisis is null || analisis == TextoOpcional(nuevo.Analisis)))
            return null;
        var dia = Fechas.UtcAMadrid(ahoraUtc).ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture);
        return $"Análisis anterior, sustituido por Claude el {dia}:\n\nEncaje: {ReglasEstado.Texto(c.Encaje)}\nPega: {pega ?? "(sin pega)"}\n\n{analisis}".TrimEnd();
    }

    /// <summary>Añade una nota con la fecha actual. Devuelve null si la candidatura no existe.</summary>
    /// <param name="origen">Lo pone quien llama, nunca el cuerpo de la petición.</param>
    public async Task<NotaDto?> AnadirNotaAsync(int candidaturaId, CrearNotaRequest peticion, Origen origen = Origen.Manual)
    {
        var texto = Obligatorio(peticion.Texto, "El texto de la nota es obligatorio.", "texto");
        ValidacionException.ExigirDefinido(origen, "origen");
        await using var db = await _factory.CreateDbContextAsync();
        if (!await db.Candidaturas.AnyAsync(c => c.Id == candidaturaId)) return null;
        await _limites.ExigirNotaNuevaAsync(db, candidaturaId);

        var nota = new Nota
        {
            CandidaturaId = candidaturaId,
            Texto = texto,
            Fecha = _reloj.AhoraUtc,
            Origen = origen
        };
        db.Notas.Add(nota);
        await db.SaveChangesAsync();
        return ANota(nota);
    }

    /// <summary>Borra una nota. Devuelve false si no existe, también si otra petición la acaba de borrar.</summary>
    public async Task<bool> BorrarNotaAsync(int notaId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var nota = await db.Notas.FirstOrDefaultAsync(n => n.Id == notaId);
        if (nota is null) return false;

        db.Notas.Remove(nota);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Las notas no tienen token: el DELETE solo no borra nada si ya no estaba.
            return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- auxiliares

    private static Task<Candidatura?> CargarCompletaAsync(AppDbContext db, int id, bool seguimiento)
    {
        var consulta = db.Candidaturas
            .Include(c => c.Empresa)
            .Include(c => c.Historial)
            .Include(c => c.Notas)
            .Include(c => c.Recordatorios)
            .Include(c => c.Documentos)
            .AsSplitQuery();
        if (!seguimiento) consulta = consulta.AsNoTracking();
        return consulta.FirstOrDefaultAsync(c => c.Id == id);
    }

    private static void CopiarDatos(GuardarCandidaturaRequest d, Candidatura c)
    {
        c.Enlace = EnlaceValidado(d.Enlace);
        c.Portal = TextoOpcional(d.Portal);
        c.Modalidad = d.Modalidad;
        c.ModalidadDetalle = TextoOpcional(d.ModalidadDetalle);
        c.Ubicacion = TextoOpcional(d.Ubicacion);
        c.Encaje = d.Encaje;
        c.Pega = TextoOpcional(d.Pega);
        c.Analisis = TextoOpcional(d.Analisis);
        c.Salario = TextoOpcional(d.Salario);
    }

    /// <summary>
    /// El tope de <see cref="GuardarCandidaturaRequest.LargoAnalisis"/>. Al editar no se exige si el análisis es el que ya
    /// había: una ficha con uno más largo (de antes del tope) se tiene que poder seguir editando en sus otros campos. Tampoco
    /// si es más corto que el que había, aunque siga pasando del tope: acortarlo poco a poco también es arreglarlo.
    /// </summary>
    private static void ValidarAnalisis(GuardarCandidaturaRequest d, string? anterior)
    {
        if (TextoOpcional(d.Analisis) is { Length: > GuardarCandidaturaRequest.LargoAnalisis } nuevo
            && nuevo != anterior && nuevo.Length >= (anterior?.Length ?? 0))
            throw new ValidacionException(MensajeAnalisisLargo, "analisis");
    }

    private static void ValidarEnums(GuardarCandidaturaRequest d)
    {
        ValidacionException.ExigirDefinido(d.Modalidad, "modalidad");
        ValidacionException.ExigirDefinido(d.Encaje, "encaje");
    }

    private static string Obligatorio(string? valor, string mensaje, string campo) =>
        string.IsNullOrWhiteSpace(valor) ? throw new ValidacionException(mensaje, campo) : valor.Trim();

    private static string? TextoOpcional(string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    private static string? EnlaceValidado(string? enlace)
    {
        var normalizado = Enlaces.Normalizar(enlace)
            ?? throw new ValidacionException("El enlace tiene que ser una dirección web.", "enlace");
        return TextoOpcional(normalizado);
    }

    /// <summary>
    /// Inicio del filtro «desde» en UTC. Una fecha sola (sin hora ni zona: <see cref="DateTimeKind.Unspecified"/>
    /// a las 00:00, que es como llega <c>?desde=2026-10-27</c>) se toma como medianoche en Madrid, que es
    /// lo que quiere decir quien filtra por día. Cualquier otra se trata como el resto de fechas de
    /// entrada (<see cref="Fechas.AUtc"/>).
    /// </summary>
    private static DateTime InicioFiltroDesde(DateTime desde) =>
        desde.Kind == DateTimeKind.Unspecified && desde.TimeOfDay == TimeSpan.Zero
            ? Fechas.MedianocheMadridEnUtc(desde)
            : Fechas.AUtc(desde);

    private static CandidaturaResumenDto AResumen(Candidatura c) => new(
        c.Id, c.EmpresaId, c.Empresa.Nombre, c.Puesto, c.Enlace, c.Portal, c.Modalidad, c.Ubicacion,
        c.Encaje, c.Pega, c.Estado, c.FechaDeteccion, c.FechaEnvio, c.FechaEstado, c.FechaUltimoCambio, c.MotivoDescarte, c.Origen);

    /// <summary>La ficha de <paramref name="c"/> con lo que dice su último análisis del encaje (<see cref="AgentesService.UltimoAnalisisAsync"/>).</summary>
    private async Task<CandidaturaDetalleDto> DetalleAsync(AppDbContext db, Candidatura c) =>
        ADetalle(c, await AgentesService.UltimoAnalisisAsync(db, c.Id) is { } analisis ? AgentesService.OfertaLeidaDe(analisis) : null);

    private CandidaturaDetalleDto ADetalle(Candidatura c, bool? ofertaLeida) => new(
        c.Id, c.EmpresaId, c.Empresa.Nombre, c.Puesto, c.Enlace, c.Portal, c.Modalidad, c.ModalidadDetalle,
        c.Ubicacion, c.Encaje, c.Pega, c.Analisis, c.Salario, c.TextoOferta, ofertaLeida, c.Estado, c.FechaDeteccion, c.FechaEnvio,
        c.FechaEstado, c.FechaUltimoCambio, c.MotivoDescarte, c.MotivoDescarteTexto, c.Origen, c.SeccionOrigen,
        ReglasEstado.EstadosPosibles(c.Estado),
        c.Historial.OrderBy(h => h.Fecha).ThenBy(h => h.Id)
            .Select(h => new CambioEstadoDto(h.Id, h.De, h.A, h.Fecha, h.Comentario, h.Origen)).ToList(),
        c.Notas.OrderByDescending(n => n.Fecha).ThenByDescending(n => n.Id).Select(ANota).ToList(),
        c.Recordatorios.OrderBy(r => r.FechaHora).ThenBy(r => r.Id)
            .Select(RecordatoriosService.ADto).ToList(),
        c.Documentos.OrderBy(d => d.Tipo).ThenByDescending(d => d.Vigente).ThenByDescending(d => d.FechaAlta).ThenByDescending(d => d.Id)
            .Select(d => DocumentosService.ADto(d, _rutas)).ToList(),
        _rutas?.HayCarpeta ?? false);

    private static NotaDto ANota(Nota n) => new(n.Id, n.CandidaturaId, n.Texto, n.Fecha, n.Origen);
}
