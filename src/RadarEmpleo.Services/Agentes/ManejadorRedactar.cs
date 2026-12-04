using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Documentos;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Redactar (F8, D2): el paso de una <see cref="Preparacion"/> en Redactando o Corrigiendo. Claude, sin herramientas,
/// propone textos por tramo y la app escribe los documentos:
/// <list type="number">
/// <item>Al preparar: lee el CV de partida (y la carta, <see cref="NombresCandidatura.CartaDe"/>) una sola vez por
/// preparación y guarda la copia en su carpeta (<see cref="CarpetaPreparacion"/>); monta el prompt con los tramos
/// (<see cref="TramoRedactar.De"/>: el núcleo, nunca el texto con bordes), y en una corrección con la versión anterior y los
/// fallos del informe.</item>
/// <item>Al aplicar: comprueba la salida (<see cref="SalidaRedactar"/>). Si las reglas de la app fallan, la preparación pasa
/// a Corrigiendo sin pasar por el revisor (o a ConFallos, sin correcciones), con los fallos en el informe. Si pasan, escribe
/// cada documento sobre una copia en <c>vuelta-n\</c> (<see cref="EditorDocx"/>, que pone los bordes), lo pasa a PDF
/// (<see cref="IConversorPdf"/>) y comprueba que ocupa 1 página; si es así, pasa a Revisando y devuelve el paso siguiente.</item>
/// </list>
/// No publica ni vincula nada ni escribe en Curriculum (eso es D3). Si al guardar la preparación salta
/// <see cref="DbUpdateConcurrencyException"/>, la han cancelado entre medias: no sigue (<see cref="OrquestadorPreparacion"/>).
/// Es scoped: el procesador usa la misma instancia para preparar y aplicar, y entre medias guarda aquí lo que leyó.
/// </summary>
public sealed class ManejadorRedactar(IDbContextFactory<AppDbContext> factory, IClock reloj, ILectorCurriculum lector,
    ComprobadorOfertaAbierta comprobador, IConversorPdf conversor, OpcionesEjecutor opciones, OpcionesPreparacion opcionesPreparacion,
    ILogger<ManejadorRedactar> log) : IManejadorTarea
{
    public const string MensajeNoSigue = "La preparación ya no está en este paso: no se ha redactado nada.";
    public const string MensajeCambiada = "La preparación ha cambiado mientras se redactaba (se ha cancelado): no sigue.";
    public const string MensajeSinCarta =
        "No está la carta de partida: tiene que estar junto al CV de partida, como «Carta_Presentacion_…» de la misma empresa.";
    public const string MensajeSinVueltaAnterior = "Falta lo que escribió la vuelta anterior: no se puede corregir. Empieza otra preparación.";
    public const string MensajeNoSeEscribe = "No se han podido escribir los documentos. Empieza otra preparación.";
    public const string MensajeCarpetaCv = "No se ha podido mirar la carpeta del CV de partida para buscar la carta.";
    public const string MensajeCvSinRemedio =
        "El CV de partida lleva el nombre de otra empresa en una parte que no se puede cambiar: elige otro CV de partida.";
    public const string MensajeCartaSinRemedio =
        "La carta de partida lleva el nombre de otra empresa en una parte que no se puede cambiar: elige otro CV de partida.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Estado? _estado;

    /// <summary>Lo que se leyó al preparar y hace falta al aplicar.</summary>
    /// <param name="Experiencia">La experiencia del perfil (<see cref="ExperienciaDelPerfil"/>): un trabajo real en la empresa del
    /// CV de partida que esté ahí no es un resto en el CV.</param>
    /// <param name="OtrasEmpresas">Las demás empresas de la app (<see cref="DatosReglasCandidatura.OtrasEmpresas"/>).</param>
    /// <param name="Oferta">El puesto y el texto de la oferta (<see cref="DatosReglasCandidatura.TextoOferta"/>).</param>
    /// <param name="FechaCarta">La fecha de la carta que pone la app (<see cref="FechaCarta"/>), o null.</param>
    private sealed record Estado(int PreparacionId, int Vuelta, DocumentoRedactar Cv, DocumentoRedactar? Carta, string EmpresaDestino,
        string? EmpresaCvPartida, string? Experiencia, IReadOnlyList<string> OtrasEmpresas, string Oferta, CambioTramo? FechaCarta);

    public DefinicionTarea Definicion { get; } = DefinicionesTareas.Redactar.ConModelo(opciones.ModeloRedactar);

    /// <summary>
    /// Las secciones del perfil cuyo encabezado («#» a «######») empieza por «Experiencia» o «Trayectoria», cada una hasta el
    /// siguiente encabezado de su nivel o mayor; null si no hay ninguna o están vacías. Solo eso dice dónde ha trabajado la
    /// persona: el resto del perfil (empresas descartadas, lo que no encaja…) puede nombrar empresas en las que no ha estado.
    /// </summary>
    public static string? ExperienciaDelPerfil(string perfil)
    {
        var secciones = new List<string>();
        int? nivel = null;
        foreach (var linea in perfil.ReplaceLineEndings(((char)10).ToString()).Split((char)10))
        {
            if (Encabezado(linea) is { } encabezado)
            {
                if (encabezado.Nivel <= nivel) nivel = null;
                if (nivel is null && (encabezado.Titulo.StartsWith("Experiencia", StringComparison.OrdinalIgnoreCase)
                    || encabezado.Titulo.StartsWith("Trayectoria", StringComparison.OrdinalIgnoreCase)))
                {
                    nivel = encabezado.Nivel;
                    secciones.Add("");
                    continue;
                }
            }
            if (nivel is not null) secciones[^1] += linea + (char)10;
        }
        var texto = string.Concat(secciones).Trim();
        return texto.Length == 0 ? null : texto;
    }

    // «## Experiencia ##» → (2, «Experiencia»): hasta tres espacios delante y de una a seis «#» seguidas de un espacio.
    private static (int Nivel, string Titulo)? Encabezado(string linea)
    {
        var sinSangria = linea.TrimStart(' ');
        if (linea.Length - sinSangria.Length > 3) return null;
        var nivel = sinSangria.TakeWhile(c => c == '#').Count();
        if (nivel is 0 or > 6 || (nivel < sinSangria.Length && !char.IsWhiteSpace(sinSangria[nivel]))) return null;
        return (nivel, sinSangria[nivel..].Trim().TrimEnd('#').Trim());
    }

    /// <summary>Redactar solo se lanza como paso de una preparación (<see cref="ColaEjecuciones.EncolarAsync(int, int, CancellationToken)"/>).</summary>
    public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion) =>
        throw new ReglaNegocioException(ColaEjecuciones.MensajeSoloConPreparacion);

    public async Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion)
    {
        Preparacion? preparacion;
        string? empresaCvPartida;
        List<string> otrasEmpresas;
        await using (var db = await factory.CreateDbContextAsync(cancelacion))
        {
            preparacion = await db.Preparaciones.AsNoTracking().Include(p => p.Candidatura).ThenInclude(c => c.Empresa)
                .FirstOrDefaultAsync(p => p.Id == ejecucion.PreparacionId, cancelacion);
            if (preparacion is null || !EnSuPaso(preparacion, ejecucion)) return PreparacionTarea.Terminada(new ResultadoTarea(MensajeNoSigue, null));
            otrasEmpresas = await db.Empresas.Where(e => e.Id != preparacion.Candidatura.EmpresaId).Select(e => e.Nombre).ToListAsync(cancelacion);
            empresaCvPartida = await EmpresaCvPartidaAsync(db, preparacion, otrasEmpresas, cancelacion);
        }

        var carpeta = Carpeta(preparacion.Id);
        // Una corrección sin la carpeta: la limpieza se ha llevado todas las vueltas (antes de copiar la partida, que la crea).
        if (preparacion.Vuelta > 0 && !carpeta.Existe) throw new ReglaNegocioException(CarpetaPreparacion.MensajeBorrada);
        string? rutaCarta = null;
        EnLaCarpeta(() => carpeta.DescartarSiNoEsDe(preparacion.CvPartidaRuta, preparacion.FechaAlta));
        var cv = Partida(carpeta, TipoDocumento.CV, () => preparacion.CvPartidaRuta);
        var carta = preparacion.ConCarta ? Partida(carpeta, TipoDocumento.Carta, () => rutaCarta = RutaCarta(preparacion.CvPartidaRuta,
                [preparacion.Candidatura.Empresa.Nombre, .. otrasEmpresas])) : null;
        EnLaCarpeta(() => carpeta.GuardarOrigen(new OrigenPartida(preparacion.CvPartidaRuta, rutaCarta, preparacion.FechaAlta)));

        // En una corrección: lo que dejó la vuelta anterior y los fallos que hay que arreglar.
        PropuestaGuardada? anterior = null;
        IReadOnlyList<FalloRedactar>? fallos = null;
        if (preparacion.Vuelta > 0)
        {
            anterior = carpeta.LeerPropuesta(preparacion.Vuelta - 1) ?? throw new ReglaNegocioException(MensajeSinVueltaAnterior);
            fallos = InformePreparacion.Leer(preparacion.InformeRevisorJson)?.ParaRedactar(preparacion.ConCarta);
        }

        // La fecha de la carta, la de hoy (o la que ya puso la vuelta anterior): Claude no la puede cambiar (lleva un año) y
        // la de partida es de otro día. Claude ya la ve puesta, y la app la escribe al aplicar.
        CambioTramo? fecha = null;
        if (carta is not null)
        {
            fecha = anterior?.FechaCarta ?? FechaCarta.Actualizar(carta, [], ReglasRecordatorio.DiaMadrid(reloj.AhoraUtc));
            if (fecha is null) log.LogInformation("La carta de partida de la preparación {Id} no tiene una fecha que poner al día.", preparacion.Id);
            else carta = [.. carta.Select(t => t.Id == fecha.Tramo ? t with { Nucleo = fecha.Texto } : t)];
        }

        var candidatura = preparacion.Candidatura;
        var (comprobacion, pagina, pegada) = await comprobador.ComprobarAsync(candidatura.Enlace, candidatura.TextoOferta, cancelacion);
        var oferta = comprobacion.TextoDeLaOferta && !string.IsNullOrWhiteSpace(pagina.Texto) ? pagina.Texto : null;
        var perfil = await lector.LeerPerfilAsync(cancelacion);
        var datos = new DatosRedactar(candidatura.Empresa.Nombre, candidatura.Puesto, candidatura.Enlace, candidatura.Ubicacion,
            ManejadorAnalizarEncaje.TextoModalidad(candidatura), oferta, TextoEncaje(candidatura.Encaje), candidatura.Pega,
            candidatura.Analisis, perfil.Texto,
            [.. cv.Select(TramoRedactar.De)],
            carta?.Select(TramoRedactar.De).ToList(),
            anterior is null ? null : ConCambios(cv, anterior.Cv),
            anterior is null || carta is null ? null : ConCambios(carta, anterior.Carta),
            fallos,
            pagina.Recortada,
            OfertaPegada: pegada);
        var prompt = PromptRedactar.Montar(datos);
        var (ofrecidosCv, ofrecidosCarta) = PromptRedactar.Ofrecidos(datos);
        var documentoCv = new DocumentoRedactar(cv, ofrecidosCv, []);
        var documentoCarta = carta is null ? null : new DocumentoRedactar(carta, ofrecidosCarta, []);
        var experiencia = ExperienciaDelPerfil(perfil.Texto);
        var textoOferta = string.Join((char)10, candidatura.Puesto, oferta ?? "");
        // Antes de pagar nada: lo que no se arregla cambiando tramos (el nombre de otra empresa en uno fijo) no merece Claude.
        var sinRemedio = SalidaRedactar.Comprobar(documentoCv, documentoCarta, new PropuestaRedactar([], [], [], [], []),
            candidatura.Empresa.Nombre, empresaCvPartida, experiencia, otrasEmpresas, textoOferta).Fallos.FirstOrDefault(f => !f.Corregible);
        if (sinRemedio is not null)
            throw new ReglaNegocioException(sinRemedio.Documento == TipoDocumento.CV ? MensajeCvSinRemedio : MensajeCartaSinRemedio);
        _estado = new Estado(preparacion.Id, preparacion.Vuelta,
            documentoCv with { Anteriores = anterior?.Cv ?? [] },
            documentoCarta is null ? null : documentoCarta with { Anteriores = anterior?.Carta ?? [] },
            candidatura.Empresa.Nombre, empresaCvPartida, experiencia, otrasEmpresas, textoOferta, fecha);

        var argumentos = ConstructorArgumentos.Construir(Definicion, Prompts.Esquema(Definicion), new ValoresArgumentos(contexto.CarpetaDatos));
        return PreparacionTarea.ConClaude(contexto.Peticion(Definicion, argumentos, prompt));
    }

    public async Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion)
    {
        var estado = _estado ?? throw new InvalidOperationException("Redactar se aplica sin haberse preparado.");
        var propuesta = SalidaRedactar.Leer(respuesta.SalidaEstructurada);
        var redaccion = SalidaRedactar.Comprobar(estado.Cv, estado.Carta, propuesta, estado.EmpresaDestino, estado.EmpresaCvPartida,
            estado.Experiencia, estado.OtrasEmpresas, estado.Oferta);

        // Antes de tocar la carpeta de la vuelta: un paso viejo no puede pisar la de otro.
        await using (var db = await factory.CreateDbContextAsync(cancelacion))
        {
            var actual = await db.Preparaciones.AsNoTracking().FirstOrDefaultAsync(p => p.Id == estado.PreparacionId, cancelacion);
            if (actual is null || !EnSuPaso(actual, ejecucion)) return new ResultadoTarea(MensajeNoSigue, null);
        }

        var carpeta = Carpeta(estado.PreparacionId);
        var fallos = redaccion.Fallos;
        try
        {
            carpeta.EmpezarVuelta(estado.Vuelta, new PropuestaGuardada(redaccion.Cv, redaccion.Carta, estado.FechaCarta));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogError("No se ha podido preparar la carpeta de la vuelta {Vuelta} de la preparación {Id} ({Fallo}).", estado.Vuelta, estado.PreparacionId,
                DatosEnLog.Fallo(error));
            throw new ReglaNegocioException(MensajeNoSeEscribe);
        }
        if (fallos.Count == 0)
        {
            var paginasCv = await EscribirAsync(carpeta, estado.Vuelta, TipoDocumento.CV, redaccion.Cv, cancelacion);
            int? paginasCarta = estado.Carta is null ? null
                : await EscribirAsync(carpeta, estado.Vuelta, TipoDocumento.Carta, redaccion.Carta, cancelacion, estado.FechaCarta);
            // Sin tramos ni cambios, las reglas solo miran las páginas.
            fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = [], PaginasCv = paginasCv, PaginasCarta = paginasCarta });
        }
        return await GuardarAsync(ejecucion, estado, propuesta, fallos, cancelacion);
    }

    /// <summary>
    /// La empresa para la que se hizo el CV de partida, cuyo nombre no puede quedar: la de la candidatura a la que está
    /// vinculado el CV o su PDF (la app solo vincula los PDF, con el mismo nombre que el .docx al lado). Si no está vinculado
    /// a ninguna, la del nombre del archivo (<see cref="NombresCandidatura.EmpresaDeCv"/>), pero solo si es la de otra
    /// empresa de la app (<paramref name="otrasEmpresas"/>, sin la de destino), y entonces con su nombre de verdad: un CV
    /// llamado «…_NET_Base», «…_NET_Master» o «…_NET_2» no es de ninguna empresa.
    /// Null si está vinculado solo a esta candidatura o no se sabe.
    /// </summary>
    private async Task<string?> EmpresaCvPartidaAsync(AppDbContext db, Preparacion preparacion, IReadOnlyList<string> otrasEmpresas,
        CancellationToken cancelacion)
    {
        string[] rutas = [preparacion.CvPartidaRuta, Path.ChangeExtension(preparacion.CvPartidaRuta, ".pdf")];
        var vinculos = await db.Documentos.Where(d => rutas.Contains(d.RutaRelativa)).OrderBy(d => d.Id)
            .Select(d => new { d.CandidaturaId, Empresa = d.Candidatura.Empresa.Nombre }).ToListAsync(cancelacion);
        if (vinculos.Count > 0) return vinculos.FirstOrDefault(v => v.CandidaturaId != preparacion.CandidaturaId)?.Empresa;

        var nombre = preparacion.CvPartidaRuta[(preparacion.CvPartidaRuta.LastIndexOf('/') + 1)..];
        if (NombresCandidatura.EmpresaDeCv(nombre, opcionesPreparacion.NombreArchivos)?.Replace(" ", "", StringComparison.Ordinal) is not { } deArchivo
            || string.Equals(deArchivo, NombresCandidatura.Empresa(preparacion.Candidatura.Empresa.Nombre), StringComparison.OrdinalIgnoreCase))
            return null;
        return otrasEmpresas.FirstOrDefault(e => NombresCandidatura.Empresa(e) is var forma && forma != NombresCandidatura.EmpresaSinNombre
            && string.Equals(deArchivo, forma, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Lleva la preparación a Revisando (sin fallos) o a Corrigiendo / ConFallos, y dice qué paso sigue.</summary>
    private async Task<ResultadoTarea> GuardarAsync(EjecucionAgente ejecucion, Estado estado, PropuestaRedactar propuesta,
        IReadOnlyList<FalloCandidatura> fallos, CancellationToken cancelacion)
    {
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var preparacion = await db.Preparaciones.FirstOrDefaultAsync(p => p.Id == estado.PreparacionId, cancelacion);
        if (preparacion is null || !EnSuPaso(preparacion, ejecucion)) return new ResultadoTarea(MensajeNoSigue, null);
        var ahora = reloj.AhoraUtc;
        string resumen;
        if (fallos.Count == 0)
        {
            preparacion.PasarARevision(ahora, Lista(propuesta.Cambios), Lista(propuesta.Puentes), Lista(propuesta.Dudas));
            resumen = estado.Carta is null ? "CV escrito: pasa a revisión." : "CV y carta escritos: pasan a revisión.";
        }
        else
        {
            // Un fallo que no se arregla cambiando tramos no gasta otra vuelta: queda en ConFallos.
            var corregibles = fallos.All(f => f.Corregible);
            var queda = preparacion.AnotarFallos(ahora, new InformePreparacion(fallos, []).Serializar(), corregibles);
            var cuantos = fallos.Count == 1 ? "1 fallo" : $"{fallos.Count} fallos";
            resumen = queda == EstadoPreparacion.Corrigiendo
                ? $"Las reglas de la app encuentran {cuantos}: se corrige (vuelta {preparacion.Vuelta} de {preparacion.VueltasMaximas})."
                : corregibles ? $"Las reglas de la app encuentran {cuantos} y no quedan correcciones."
                : $"Las reglas de la app encuentran {cuantos}, y alguno no se puede corregir cambiando textos.";
        }
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateConcurrencyException)
        {
            // «Cancelar» la ha guardado entre medias: ya está como debe y al cerrar solo se le suma el coste.
            return new ResultadoTarea(MensajeCambiada, null);
        }
        return new ResultadoTarea(resumen, null, preparacion.EsActiva ? new PasoPreparacion(preparacion.Id, preparacion.Paso) : null);
    }

    /// <summary>
    /// Escribe el documento de la vuelta sobre la copia de partida, lo pasa a PDF y devuelve sus páginas. Con
    /// <paramref name="deLaApp"/>, un cambio que decide la app (la fecha de la carta) y que puede tocar un tramo fijo.
    /// </summary>
    private async Task<int> EscribirAsync(CarpetaPreparacion carpeta, int vuelta, TipoDocumento tipo, IReadOnlyList<CambioTramo> cambios,
        CancellationToken cancelacion, CambioTramo? deLaApp = null)
    {
        var docx = carpeta.Docx(vuelta, tipo);
        try
        {
            EditorDocx.CopiarYAplicar(carpeta.Partida(tipo), docx, cambios, log, deLaApp is null ? null : [deLaApp]);
        }
        catch (Exception error) when (error is ValidacionException or ReglaNegocioException or IOException or UnauthorizedAccessException)
        {
            // Las reglas ya han dejado fuera lo que el editor rechaza: si pasa, es un fallo nuestro.
            log.LogError("No se ha podido escribir {Documento} de la vuelta {Vuelta} ({Fallo}).", tipo, vuelta, DatosEnLog.Fallo(error));
            throw new ReglaNegocioException(MensajeNoSeEscribe);
        }
        try
        {
            var paginas = await conversor.ConvertirAsync(docx, carpeta.Pdf(vuelta, tipo), cancelacion);
            return Math.Max(paginas.PaginasWord, paginas.PaginasPdf);
        }
        catch (ConversionPdfException error)
        {
            log.LogWarning("No se ha podido pasar {Documento} a PDF ({Fallo}): {Detalle}", tipo, error.Fallo, error.Detalle);
            throw new ReglaNegocioException($"No se ha podido pasar {(tipo == TipoDocumento.CV ? "el CV" : "la carta")} a PDF: {error.Message}");
        }
    }

    /// <summary>
    /// Los tramos de un documento de partida: de la copia de la preparación si ya está; si no, de Curriculum (solo
    /// lectura), y se guarda la copia. Tiene que ser un .docx apto y con texto.
    /// </summary>
    /// <param name="rutaRelativa">Dónde está en Curriculum; solo se busca si todavía no hay copia (la carta se ha podido mover).</param>
    private IReadOnlyList<Tramo> Partida(CarpetaPreparacion carpeta, TipoDocumento tipo, Func<string> rutaRelativa)
    {
        var nombre = tipo == TipoDocumento.CV ? "el CV de partida" : "la carta de partida";
        byte[] contenido;
        try
        {
            if (File.Exists(carpeta.Partida(tipo)))
            {
                contenido = File.ReadAllBytes(carpeta.Partida(tipo));
            }
            else
            {
                var leido = lector.LeerDocumento(rutaRelativa())
                    ?? throw new ReglaNegocioException($"No está {nombre} en la carpeta Curriculum.");
                using var original = leido.Contenido;
                using var copia = new MemoryStream();
                original.CopyTo(copia);
                contenido = copia.ToArray();
            }
        }
        catch (ValidacionException)
        {
            throw new ReglaNegocioException($"La ruta {(tipo == TipoDocumento.CV ? "del CV" : "de la carta")} de partida no es válida.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("No se ha podido leer {Documento} ({Fallo}).", nombre, DatosEnLog.Fallo(error));
            throw new ReglaNegocioException($"No se ha podido leer {nombre}: puede que esté abierto en otro programa.");
        }

        LecturaDocx lectura;
        try
        {
            lectura = LectorDocx.Tramos(new MemoryStream(contenido, writable: false), log);
        }
        catch (ValidacionException error)
        {
            throw new ReglaNegocioException($"No se puede usar {nombre}. {error.Message}");
        }
        if (lectura.MotivoNoApto is { } motivo) throw new ReglaNegocioException(motivo);
        if (lectura.Tramos.Count == 0) throw new ReglaNegocioException($"{char.ToUpperInvariant(nombre[0])}{nombre[1..]} no tiene texto que adaptar.");
        try
        {
            carpeta.GuardarPartida(tipo, contenido);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogError("No se ha podido guardar la copia ({Documento}) ({Fallo}).", nombre, DatosEnLog.Fallo(error));
            throw new ReglaNegocioException(MensajeNoSeEscribe);
        }
        return [.. lectura.Tramos.Select(t => t with { Documento = tipo })];
    }

    /// <summary>La carta de partida: la que va con el CV de partida en su misma carpeta (<see cref="NombresCandidatura.CartaDe"/>).</summary>
    private string RutaCarta(string rutaCv, IReadOnlyList<string> empresas)
    {
        var barra = rutaCv.LastIndexOf('/');
        var (carpeta, nombreCv) = barra < 0 ? ("", rutaCv) : (rutaCv[..barra], rutaCv[(barra + 1)..]);
        List<string> nombres;
        try
        {
            nombres = [.. lector.LeerDocumentosDisponibles().Where(a => a.Carpeta == carpeta).Select(a => a.NombreArchivo)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("No se ha podido listar la carpeta del CV de partida ({Fallo}).", DatosEnLog.Fallo(error));
            throw new ReglaNegocioException(MensajeCarpetaCv);
        }
        var carta = NombresCandidatura.CartaDe(nombreCv, nombres, opcionesPreparacion.NombreArchivos, empresas) ?? throw new ReglaNegocioException(MensajeSinCarta);
        return carpeta.Length == 0 ? carta : $"{carpeta}/{carta}";
    }

    private CarpetaPreparacion Carpeta(int preparacionId) => new(opciones.CarpetaPreparaciones, preparacionId);

    /// <summary>Un cambio en la carpeta de la preparación; si el disco no deja, el mensaje de siempre.</summary>
    private void EnLaCarpeta(Action cambio)
    {
        try
        {
            cambio();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogError("No se ha podido preparar la carpeta de una preparación ({Fallo}).", DatosEnLog.Fallo(error));
            throw new ReglaNegocioException(MensajeNoSeEscribe);
        }
    }

    /// <summary>La preparación sigue en el paso de esta ejecución (redactando o corrigiendo).</summary>
    private static bool EnSuPaso(Preparacion preparacion, EjecucionAgente ejecucion) =>
        preparacion.Estado is EstadoPreparacion.Redactando or EstadoPreparacion.Corrigiendo && preparacion.Paso == ejecucion.Paso;

    /// <summary>Los tramos como los dejó la vuelta anterior: los mismos, con su texto cambiado donde lo hubo.</summary>
    internal static List<TramoRedactar> ConCambios(IReadOnlyList<Tramo> partida, IReadOnlyList<CambioTramo> cambios)
    {
        var nuevos = cambios.ToDictionary(c => c.Tramo, c => c.Texto, StringComparer.Ordinal);
        return [.. partida.Select(t => nuevos.TryGetValue(t.Id, out var texto) ? TramoRedactar.De(t) with { Texto = texto } : TramoRedactar.De(t))];
    }

    internal static string? TextoEncaje(Encaje encaje) => encaje switch
    {
        Encaje.SinValorar => null,
        Encaje.TiroLargo => "Tiro largo",
        var otro => otro.ToString()
    };

    private static string Lista(IReadOnlyList<string> frases) => JsonSerializer.Serialize(frases, Json);
}
