using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Ofertas;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// AnalizarEncaje (apartado 6 del plan y añadidos de la F7b). Antes de lanzar Claude comprueba si la oferta sigue
/// publicada con una sola descarga de la página, que es la que va al prompt (<see cref="ComprobadorOfertaAbierta"/>): si
/// está cerrada, termina sin Claude y sin gastar; si no se sabe, analiza igual y lo dice. Al terminar valida la salida, le
/// quita lo que no se ve y la aplica con <see cref="CandidaturasService.AplicarAnalisisAgenteAsync"/>. Si la candidatura se
/// ha descartado o cerrado mientras esperaba en la cola o mientras Claude trabajaba, no se analiza o no se guarda. Es scoped: el procesador usa la misma
/// instancia para preparar y aplicar una ejecución, y entre medias guarda aquí lo que se supo de la oferta.
/// </summary>
public sealed partial class ManejadorAnalizarEncaje(IDbContextFactory<AppDbContext> factory, ComprobadorOfertaAbierta comprobador,
    ILectorCurriculum lector, CandidaturasService candidaturas) : IManejadorTarea
{
    public const string MensajeCandidaturaBorrada = "La candidatura ya no existe: no se ha guardado nada.";
    public const string MensajeOfertaCerrada = "La oferta ya no está publicada: no se ha analizado.";
    /// <summary>
    /// El aviso del resumen cuando no se ha podido leer la oferta ni hay texto pegado: cómo arreglarlo. Va detrás de la pega;
    /// si no cabe entero, va <see cref="MensajeOfertaSinLeerCorto"/> (la ficha lo dice con su botón, por <c>ofertaLeida</c>).
    /// </summary>
    public const string MensajeOfertaSinLeer = "No se ha podido leer la oferta: pégala en «Texto de la oferta», en esta ficha, y vuelve a analizar.";

    /// <summary>El aviso de <see cref="MensajeOfertaSinLeer"/> cuando con la pega no cabe entero: siempre queda, recortando la pega.</summary>
    public const string MensajeOfertaSinLeerCorto = "No se pudo leer la oferta.";
    public const string MensajeCandidaturaFinal = "La candidatura está descartada o cerrada: no hace falta analizar su encaje.";
    public const string MensajeCandidaturaFinalSinGuardar =
        "La candidatura se ha descartado o cerrado mientras se analizaba: no se ha guardado el análisis.";

    /// <summary>Largo máximo del resumen que se enseña en la lista.</summary>
    public const int LargoResumen = 120;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Los encajes que puede dar Claude, con su texto exacto del esquema («Alto», «Medio», «TiroLargo» y «No»).</summary>
    private static readonly Dictionary<string, Encaje> Encajes =
        PuntuacionEncaje.Niveles.ToDictionary(e => e.ToString(), StringComparer.Ordinal);

    private ComprobacionOferta _oferta = new(EstadoOferta.NoSeSabe, "No se ha comprobado la oferta.");
    private bool _ofertaLeida;
    private bool _ofertaPegada;

    public DefinicionTarea Definicion => DefinicionesTareas.AnalizarEncaje;

    public async Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion)
    {
        if (candidaturaId is not { } id) throw new ValidacionException("Falta la candidatura.", "candidaturaId");
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        var estado = await db.Candidaturas.Where(c => c.Id == id).Select(c => (EstadoCandidatura?)c.Estado).FirstOrDefaultAsync(cancelacion);
        if (estado is not { } actual) return false;
        if (ReglasEstado.EsFinal(actual)) throw new ReglaNegocioException(MensajeCandidaturaFinal);
        return true;
    }

    public async Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion)
    {
        Candidatura? candidatura = null;
        if (ejecucion.CandidaturaId is { } id)
        {
            await using var db = await factory.CreateDbContextAsync(cancelacion);
            candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Empresa).FirstOrDefaultAsync(c => c.Id == id, cancelacion);
        }
        if (candidatura is null) return PreparacionTarea.Terminada(new ResultadoTarea(MensajeCandidaturaBorrada, null));
        // Se encoló abierta, pero ha podido descartarse o cerrarse mientras esperaba en la cola: ni se descarga ni se gasta.
        if (ReglasEstado.EsFinal(candidatura.Estado)) return PreparacionTarea.Terminada(new ResultadoTarea(MensajeCandidaturaFinal, null));

        // Con el texto pegado en la ficha no se descarga nada: va ese texto, como DATOS, igual que el descargado.
        var (comprobacion, pagina, pegada) = await comprobador.ComprobarAsync(candidatura.Enlace, candidatura.TextoOferta, cancelacion);
        _oferta = comprobacion;
        // Un muro de inicio de sesión, una portada u otra web no son la oferta: se analiza con la ficha.
        _ofertaLeida = comprobacion.TextoDeLaOferta && !string.IsNullOrWhiteSpace(pagina.Texto);
        _ofertaPegada = pegada;
        if (comprobacion.Estado == EstadoOferta.Cerrada)
            return PreparacionTarea.Terminada(new ResultadoTarea(MensajeOfertaCerrada, Guardado(null)));

        var perfil = await lector.LeerPerfilAsync(cancelacion);
        var prompt = PromptAnalizarEncaje.Montar(new DatosAnalisisEncaje(candidatura.Empresa.Nombre, candidatura.Puesto,
            candidatura.Enlace, candidatura.Ubicacion, TextoModalidad(candidatura), _ofertaLeida ? pagina.Texto : null, perfil.Texto,
            pagina.Recortada, comprobacion.Estado == EstadoOferta.NoSeSabe ? comprobacion.Motivo : null, pegada));
        var argumentos = ConstructorArgumentos.Construir(Definicion, Prompts.Esquema(Definicion), new ValoresArgumentos(contexto.CarpetaDatos));
        return PreparacionTarea.ConClaude(contexto.Peticion(Definicion, argumentos, prompt));
    }

    public async Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion)
    {
        var resultado = Validar(respuesta.SalidaEstructurada);
        var json = Guardado(resultado);
        var aplicado = ejecucion.CandidaturaId is { } id
            ? await candidaturas.AplicarAnalisisAgenteAsync(id, resultado)
            : AnalisisAplicado.NoExiste;
        return new ResultadoTarea(aplicado switch
        {
            AnalisisAplicado.Aplicado => Resumen(resultado),
            AnalisisAplicado.EstadoFinal => MensajeCandidaturaFinalSinGuardar,
            _ => MensajeCandidaturaBorrada
        }, json);
    }

    /// <summary>
    /// La salida de Claude con los límites de la tabla 4.4 y sin lo que no se ve (<see cref="Limpio"/>); si no los cumple,
    /// <see cref="MensajesEjecucion.SalidaNoValida"/>. El encaje tiene que ser uno de <see cref="Encajes"/> tal cual: el
    /// conversor de enumerados aceptaría también «alto», « Alto» o «Alto, Medio».
    /// </summary>
    private static ResultadoAnalisisEncaje Validar(JsonElement? salida)
    {
        try
        {
            if (salida is { ValueKind: JsonValueKind.Object } objeto
                && objeto.TryGetProperty("encaje", out var encaje) && encaje.ValueKind == JsonValueKind.String
                && Encajes.TryGetValue(encaje.GetString()!, out var exacto)
                && objeto.Deserialize<ResultadoAnalisisEncaje>(Json) is { } resultado
                // Con la clave repetida («encaje» y «Encaje») el conversor se queda con la última: tiene que ser la misma.
                && resultado.Encaje == exacto
                && Validator.TryValidateObject(resultado, new ValidationContext(resultado), null, validateAllProperties: true))
                return resultado with { Pega = Limpio(resultado.Pega), Analisis = Limpio(resultado.Analisis) };
        }
        catch (JsonException)
        {
            // Un tipo que no es el del esquema o un encaje que no existe: no se entiende, como lo que falta.
        }
        throw new ReglaNegocioException(MensajesEjecucion.SalidaNoValida);
    }

    /// <summary>
    /// Lo que escribe Claude, antes de guardarlo en la ficha: sin controles, sin caracteres de formato (ancho cero, marcas de
    /// dirección del texto), sin uso privado y sin selectores de variante (<see cref="PlantillaPrompt.QuitarInvisibles"/>).
    /// Una oferta podría pedirle que los escribiera para esconder texto o darle la vuelta a lo que se ve.
    /// </summary>
    /// <remarks>
    /// Se salvan las dos uniones que forman un emoji compuesto y no esconden nada: el «ancho cero con unión» entre dos
    /// símbolos (una familia, una profesión) y el selector de variante U+FE0F detrás de un símbolo (un corazón en color).
    /// </remarks>
    private static string Limpio(string texto)
    {
        var limpio = new StringBuilder(texto.Length);
        var desde = 0;
        foreach (Match union in UnionDeEmoji().Matches(texto))
        {
            limpio.Append(PlantillaPrompt.QuitarInvisibles(texto[desde..union.Index])).Append(union.Value);
            desde = union.Index + union.Length;
        }
        return limpio.Append(PlantillaPrompt.QuitarInvisibles(texto[desde..])).ToString().Trim();
    }

    // U+200D entre dos símbolos (o mitades de un par de sustitutos, que es como va un emoji) y U+FE0F detrás de uno.
    [GeneratedRegex(@"(?<=[\p{So}\p{Cs}\uFE0F])\u200D(?=[\p{So}\p{Cs}])|(?<=[\p{So}\p{Sm}\p{Cs}])\uFE0F", RegexOptions.CultureInvariant)]
    private static partial Regex UnionDeEmoji();

    private string Guardado(ResultadoAnalisisEncaje? r) => JsonSerializer.Serialize(
        new AnalisisEncajeGuardado(_oferta.Estado, _oferta.Motivo, _ofertaLeida, r?.Encaje, r?.Pega, r?.Analisis), Json);

    /// <summary>
    /// «Encaje medio. Pega: …», con el aviso si no se sabe si sigue abierta delante de la pega, en 120 caracteres como mucho y
    /// sin partir un emoji al recortar. Si la oferta no se ha leído, el aviso va detrás de la pega: entero si cabe y si no,
    /// el corto (<see cref="MensajeOfertaSinLeerCorto"/>), que siempre queda aunque haya que recortar la pega.
    /// </summary>
    private string Resumen(ResultadoAnalisisEncaje r)
    {
        var encaje = r.Encaje switch
        {
            Encaje.Alto => "Encaje alto.",
            Encaje.Medio => "Encaje medio.",
            Encaje.TiroLargo => "Tiro largo.",
            _ => "No encaja."
        };
        var aviso = !_ofertaLeida ? ""
            : _ofertaPegada && _oferta.Estado == EstadoOferta.NoSeSabe ? $" {ComprobadorOfertaAbierta.MensajeTextoPegado}"
            : _oferta.Estado == EstadoOferta.NoSeSabe ? " No se sabe si sigue abierta." : "";
        var pega = string.Join(' ', r.Pega.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var texto = $"{encaje}{aviso} " + (pega.Length > 0 ? $"Pega: {pega}" : "Sin pega.");
        if (_ofertaLeida) return Encajar(texto, "");
        var entero = $"{texto} {MensajeOfertaSinLeer}";
        return entero.Length <= LargoResumen ? entero : Encajar(texto, $" {MensajeOfertaSinLeerCorto}");
    }

    /// <summary><paramref name="texto"/> y detrás <paramref name="final"/> en <see cref="LargoResumen"/>: si no cabe, se recorta el texto con «…».</summary>
    private static string Encajar(string texto, string final)
    {
        var cabe = LargoResumen - final.Length;
        return (texto.Length <= cabe ? texto : Textos.Recortar(texto, cabe - 1).TrimEnd() + "…") + final;
    }

    /// <summary>La modalidad como va a los prompts: «Híbrido (2 días en Madrid)».</summary>
    internal static string TextoModalidad(Candidatura c)
    {
        var tipo = c.Modalidad switch
        {
            Modalidad.Hibrido => "Híbrido",
            Modalidad.NoIndicada => "No indicada",
            var otra => otra.ToString()
        };
        return string.IsNullOrWhiteSpace(c.ModalidadDetalle) ? tipo : $"{tipo} ({c.ModalidadDetalle.Trim()})";
    }
}
