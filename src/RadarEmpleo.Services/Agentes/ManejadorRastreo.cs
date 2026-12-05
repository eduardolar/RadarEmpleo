using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Rastreos;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Rastreo (F7c, apartado 6 del plan): Claude busca ofertas nuevas y deja su informe en
/// <c>rastreos\rastreo_AAAA-MM-DD(_N).md</c>, el único archivo que puede escribir. Antes de lanzarlo, la app lee los
/// informes que ya hay, elige el nombre del nuevo (<see cref="NombreInformeRastreo.Siguiente"/>: nunca pisa el de los
/// lunes) y le pasa como datos el perfil y las ofertas que ya están en la app. Al terminar valida la salida, busca ese
/// informe, lo lee como cualquier otro (<see cref="RastreosService.EscanearAsync"/>) y lo deja con origen App y su
/// ejecución. Las ofertas cuyo enlace no es de un portal de la lista, o que están en el informe pero no en la respuesta, no
/// se dan por buenas: quedan dejadas de lado y el resumen lo dice. El registro y el perfil nunca se tocan. Es scoped: el
/// procesador usa la misma instancia para preparar y aplicar una ejecución, y entre medias guarda aquí el nombre del informe.
/// </summary>
public sealed class ManejadorRastreo(IDbContextFactory<AppDbContext> factory, ILectorCurriculum lector, RutasCurriculum rutas,
    RastreosService rastreos, OpcionesEjecutor opciones, IClock reloj) : IManejadorTarea
{
    public const string MensajeSinInforme = "Claude ha terminado sin dejar el informe.";
    public const string MensajePerfilVacio =
        $"Tu perfil de búsqueda ({RutasCurriculum.ArchivoPerfil}) está vacío. Escribe qué buscas y vuelve a intentarlo.";

    /// <summary>Como mucho, los días hacia atrás desde los que se busca.</summary>
    public const int DiasMaximos = 14;

    /// <summary>Límite del esquema (<c>prompts/rastreo.schema.json</c>) de cada portal sin revisar.</summary>
    public const int LargoPortal = 100;

    // Lo que devuelve Claude se lee estricto: sin propiedades de más ni repetidas, sin nombres en otra caja, con todas las
    // del esquema y sin null donde no cabe. El encaje se lee como texto y se compara aparte, letra a letra.
    private static readonly JsonSerializerOptions Lectura = new(JsonSerializerOptions.Strict)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions Guardado = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Los encajes que puede dar el Rastreo, con su texto exacto del esquema: «Alto», «Medio» y «TiroLargo».</summary>
    private static readonly Dictionary<string, Encaje> Encajes =
        new[] { Encaje.Alto, Encaje.Medio, Encaje.TiroLargo }.ToDictionary(e => e.ToString(), StringComparer.Ordinal);

    // El informe que se ha dejado escribir en esta ejecución: lo apunta ConstruirAsync y lo busca AplicarAsync.
    private string? _nombre;

    /// <summary>La de <see cref="DefinicionesTareas.Rastreo"/>, con el modelo de la configuración si lo hay.</summary>
    public DefinicionTarea Definicion { get; } = DefinicionesTareas.Rastreo.ConModelo(opciones.ModeloRastreo);

    /// <summary>Sin carpeta, sin perfil o con el perfil vacío no se encola nada (409).</summary>
    public async Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion)
    {
        if (candidaturaId is not null) throw new ValidacionException("Esta tarea no va con una candidatura.", "candidaturaId");
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);
        await LeerPerfilAsync(cancelacion);
        return true;
    }

    public async Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion)
    {
        // El perfil ha podido vaciarse o borrarse mientras esperaba en la cola: sin él no se lanza ni se gasta.
        var perfil = await LeerPerfilAsync(cancelacion);
        try
        {
            // Para que las «ya vistas» lleven también lo de los informes que la app todavía no ha leído.
            await rastreos.EscanearAsync();
        }
        catch (ReglaNegocioException)
        {
            // Si no se puede leer ahora, se lanza con lo que ya hay en la BD.
        }

        var hoy = DateOnly.FromDateTime(Fechas.UtcAMadrid(reloj.AhoraUtc));
        var informes = await lector.LeerInformesRastreoAsync(cancelacion);
        // También cuentan los que no se han podido leer: su nombre está ocupado igual.
        var nombre = NombreInformeRastreo.Siguiente(hoy,
            informes.Informes.Select(i => i.RutaRelativa).Concat(informes.Json).Concat(informes.NoLeidos).Concat(informes.NoUtf8));

        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var vistas = await YaVistasAsync(db, cancelacion);
        var ultimo = await db.Rastreos.AsNoTracking().Select(r => (DateOnly?)r.Fecha).MaxAsync(cancelacion);

        var prompt = PromptRastreo.Montar(new DatosRastreo(perfil, vistas, Desde(hoy, ultimo), hoy, nombre));
        var argumentos = ConstructorArgumentos.Construir(Definicion, Prompts.Esquema(Definicion),
            new ValoresArgumentos(contexto.CarpetaDatos, nombre));
        // Apuntado en la ejecución: si no acaba bien y el archivo se queda, la app sabe que ese informe es suyo.
        await db.EjecucionesAgente.Where(e => e.Id == ejecucion.Id)
            .ExecuteUpdateAsync(c => c.SetProperty(e => e.ParametrosJson, NombreInformeRastreo.AParametros(nombre)), cancelacion);
        _nombre = nombre;
        return PreparacionTarea.ConClaude(contexto.Peticion(Definicion, argumentos, prompt));
    }

    /// <summary>
    /// Desde qué día se busca: el del último rastreo guardado, pero como mucho <see cref="DiasMaximos"/> días atrás (también
    /// si no hay ninguno) y nunca después de <paramref name="hoy"/> (un informe con fecha de mañana). Pura.
    /// </summary>
    public static DateOnly Desde(DateOnly hoy, DateOnly? ultimoRastreo)
    {
        var limite = hoy.AddDays(-DiasMaximos);
        return ultimoRastreo is not { } ultimo || ultimo < limite ? limite : ultimo > hoy ? hoy : ultimo;
    }

    /// <summary>
    /// Si el informe está, se lee y queda con origen App y su ejecución <b>también cuando esto acaba en Error</b> (la salida
    /// no vale): entonces todas sus ofertas quedan dejadas de lado, para que un «Buscar» posterior no las dé por buenas.
    /// </summary>
    public async Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion)
    {
        var nombre = _nombre ?? throw new InvalidOperationException("El rastreo se aplica con el manejador que lo ha preparado.");
        ResultadoRastreo? resultado = null;
        ReglaNegocioException? salidaNoValida = null;
        try
        {
            resultado = Validar(respuesta.SalidaEstructurada);
        }
        catch (ReglaNegocioException error)
        {
            salidaNoValida = error;
        }

        // El que la app dejó escribir, no otro. Si no está, no es UTF-8 (no sale entre los leídos) o es enorme, no hay informe.
        var ruta = $"{RutasCurriculum.CarpetaInformesRastreo}/{nombre}";
        var informe = (await lector.LeerInformesRastreoAsync(cancelacion)).Informes
            .FirstOrDefault(i => string.Equals(i.RutaRelativa, ruta, StringComparison.OrdinalIgnoreCase));
        if (informe is not null && !ReglasInformeRastreo.CabeEnElTamano(informe.Texto)) informe = null;

        RastreoRevisadoDto? revisado = null;
        if (informe is not null)
        {
            await rastreos.EscanearAsync();
            // Se decide sobre las ofertas guardadas y en la misma toma del cerrojo que el marcado. Sin salida que valga, todas.
            revisado = await rastreos.MarcarDeLaAppYApartarAsync(informe.RutaRelativa, ejecucion.Id,
                resultado?.Ofertas.Select(o => o.Enlace).ToList());
        }
        if (salidaNoValida is not null) throw salidaNoValida;
        if (informe is null || revisado is null) throw new ReglaNegocioException(MensajeSinInforme);

        var deFuera = ReglasInformeRastreo.EnlacesDeFuera([informe.Texto, .. resultado!.Ofertas.Select(o => o.Enlace)]).Count;
        return new ResultadoTarea(Resumen(revisado.Pendientes, resultado.PortalesSinRevisar.Count, deFuera, revisado.ApartadasPorEnlace,
                revisado.ApartadasPorOtroMotivo),
            JsonSerializer.Serialize(resultado, Guardado));
    }

    /// <summary>
    /// «12 ofertas nuevas en el rastreo de hoy.» (las que quedan pendientes) y, si los hay, «2 portales sin revisar.»,
    /// «3 enlaces de fuera de los portales: míralos con cuidado.», «2 ofertas apartadas porque su enlace no es de un portal
    /// conocido o lleva datos de más: míralas antes de descartarlas.» y «1 oferta apartada que no estaba en la respuesta de Claude: mírala
    /// antes de descartarla.». Pura.
    /// </summary>
    public static string Resumen(int ofertas, int portalesSinRevisar, int enlacesDeFuera, int apartadasPorEnlace, int apartadasSinRespuesta)
    {
        var texto = ofertas switch
        {
            0 => "Ninguna oferta nueva en el rastreo de hoy.",
            1 => "1 oferta nueva en el rastreo de hoy.",
            var n => $"{n} ofertas nuevas en el rastreo de hoy."
        };
        texto += portalesSinRevisar switch
        {
            0 => "",
            1 => " 1 portal sin revisar.",
            var n => $" {n} portales sin revisar."
        };
        texto += enlacesDeFuera switch
        {
            0 => "",
            1 => " 1 enlace de fuera de los portales: míralo con cuidado.",
            var n => $" {n} enlaces de fuera de los portales: míralos con cuidado."
        };
        texto += apartadasPorEnlace switch
        {
            0 => "",
            1 => " 1 oferta apartada porque su enlace no es de un portal conocido o lleva datos de más: mírala antes de descartarla.",
            var n => $" {n} ofertas apartadas porque su enlace no es de un portal conocido o lleva datos de más: míralas antes de descartarlas."
        };
        return texto + apartadasSinRespuesta switch
        {
            0 => "",
            1 => " 1 oferta apartada que no estaba en la respuesta de Claude: mírala antes de descartarla.",
            var n => $" {n} ofertas apartadas que no estaban en la respuesta de Claude: míralas antes de descartarlas."
        };
    }

    /// <summary>
    /// La salida de Claude contra el esquema (tabla 4.4): lectura estricta (sin campos de más, de menos ni repetidos, con
    /// sus tipos) y los límites de <see cref="ResultadoRastreo"/> y de cada <see cref="OfertaRastreada"/>, una a una
    /// (DataAnnotations no entra en las listas). El encaje tiene que ser exactamente «Alto», «Medio» o «TiroLargo». Los
    /// textos se quedan en una línea y sin lo que no se ve (<see cref="PlantillaPrompt.QuitarInvisibles"/>); la empresa y
    /// el puesto no pueden quedar vacíos. El enlace tiene que ser una dirección https entera y sin espacios ni invisibles:
    /// no se limpia, se rechaza. Si algo no cumple, toda la salida es <see cref="MensajesEjecucion.SalidaNoValida"/>. Que el
    /// enlace sea de un portal de la lista no se mira aquí: eso no tumba la salida, aparta la oferta (<see cref="AplicarAsync"/>).
    /// </summary>
    /// <exception cref="ReglaNegocioException">La salida no cumple el esquema.</exception>
    public static ResultadoRastreo Validar(JsonElement? salida)
    {
        try
        {
            if (salida is { ValueKind: JsonValueKind.Object } objeto && objeto.Deserialize<SalidaCruda>(Lectura) is { } cruda
                && cruda.Ofertas.All(o => o is not null && Encajes.ContainsKey(o.Encaje) && EsEnlaceHttps(o.Enlace))
                && cruda.PortalesSinRevisar.All(p => p is not null && Largo(Linea(p)) <= LargoPortal))
            {
                var resultado = new ResultadoRastreo(
                    Linea(cruda.Resumen),
                    cruda.Ofertas.Select(o => new OfertaRastreada(Linea(o!.Empresa), Linea(o.Puesto), o.Enlace, Encajes[o.Encaje],
                        o.Pega is null ? null : Linea(o.Pega))).ToList(),
                    cruda.PortalesSinRevisar.Select(p => Linea(p!)).Where(p => p.Length > 0).ToList());
                if (Cumple(resultado) && resultado.Ofertas.All(Cumple)) return resultado;
            }
        }
        catch (JsonException)
        {
            // Un tipo que no es el del esquema, o un campo de más, de menos o repetido.
        }
        throw new ReglaNegocioException(MensajesEjecucion.SalidaNoValida);
    }

    private static bool Cumple(object valor) =>
        Validator.TryValidateObject(valor, new ValidationContext(valor), null, validateAllProperties: true);

    private static bool EsEnlaceHttps(string enlace) =>
        enlace.StartsWith("https://", StringComparison.Ordinal)
        && !enlace.Any(char.IsWhiteSpace) && PlantillaPrompt.QuitarInvisibles(enlace) == enlace
        && Uri.TryCreate(enlace, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0;

    /// <summary>Sin saltos de ningún tipo ni tabuladores (pasan a espacio), sin invisibles y sin espacios en los extremos.</summary>
    private static string Linea(string valor) =>
        PlantillaPrompt.QuitarInvisibles(PlantillaPrompt.EnUnaLinea(valor).Replace('\t', ' ')).Trim();

    private static int Largo(string texto) => texto.EnumerateRunes().Count();

    /// <exception cref="ReglaNegocioException">Falta la carpeta o el perfil, no se puede leer o está vacío.</exception>
    private async Task<string> LeerPerfilAsync(CancellationToken cancelacion)
    {
        var perfil = (await lector.LeerPerfilAsync(cancelacion)).Texto;
        // Se mide lo que de verdad iría al prompt: un perfil que solo tiene invisibles cuenta como vacío.
        return string.IsNullOrWhiteSpace(PlantillaPrompt.Normalizar(perfil, unaLinea: false, neutralizar: false))
            ? throw new ReglaNegocioException(MensajePerfilVacio)
            : perfil;
    }

    /// <summary>
    /// Lo que ya está en la app, las más recientes primero: las candidaturas (por su fecha de detección) y las ofertas de
    /// los rastreos (por el día de su rastreo). Una oferta que ya es candidatura sale una sola vez (por su enlace). No van
    /// las que la app apartó porque su rastreo no terminó bien (<see cref="ReglasInformeRastreo.MotivoRastreoSinTerminar"/>):
    /// nadie las ha comprobado y, si fueran como «ya vistas», Claude no las volvería a proponer nunca.
    /// </summary>
    private static async Task<List<OfertaYaVista>> YaVistasAsync(AppDbContext db, CancellationToken cancelacion)
    {
        var candidaturas = await db.Candidaturas.AsNoTracking()
            .Select(c => new { Empresa = c.Empresa.Nombre, c.Puesto, c.Enlace, Fecha = c.FechaDeteccion, c.Id })
            .ToListAsync(cancelacion);
        var ofertas = await db.OfertasRastreo.AsNoTracking()
            .Where(o => o.Estado != EstadoOfertaRastreo.Ignorada || o.MotivoApartada != ReglasInformeRastreo.MotivoRastreoSinTerminar)
            .Select(o => new { o.Empresa, o.Puesto, o.Enlace, o.Rastreo.Fecha, o.Id })
            .ToListAsync(cancelacion);

        var todas = candidaturas.Select(c => (Oferta: new OfertaYaVista(c.Empresa, c.Puesto, c.Enlace), c.Fecha, Orden: 0, c.Id))
            .Concat(ofertas.Select(o => (Oferta: new OfertaYaVista(o.Empresa, o.Puesto, o.Enlace),
                Fecha: Fechas.MedianocheMadridEnUtc(o.Fecha.ToDateTime(TimeOnly.MinValue)), Orden: 1, o.Id)))
            .OrderByDescending(v => v.Fecha).ThenBy(v => v.Orden).ThenByDescending(v => v.Id);
        var enlaces = new HashSet<string>(StringComparer.Ordinal);
        return todas.Where(v => Enlaces.ParaComparar(v.Oferta.Enlace) is not { } clave || enlaces.Add(clave)).Select(v => v.Oferta).ToList();
    }

    // Lo que dice el esquema, con el encaje como texto para compararlo aquí letra a letra.
    private sealed record SalidaCruda(string Resumen, IReadOnlyList<OfertaCruda?> Ofertas, IReadOnlyList<string?> PortalesSinRevisar);

    private sealed record OfertaCruda(string Empresa, string Puesto, string Enlace, string Encaje, string? Pega = null);
}
