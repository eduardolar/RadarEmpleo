using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que queda de la salida de MejorarPerfil: las propuestas que se pueden aceptar y las descartadas.</summary>
public sealed record PropuestasValidadas(IReadOnlyList<PropuestaPerfil> Propuestas, IReadOnlyList<PropuestaPerfilDescartada> Descartadas);

/// <summary>
/// Comprueba la salida de MejorarPerfil, sin BD ni reloj. La estructura del esquema vale entera o es
/// <see cref="MensajesEjecucion.SalidaNoValida"/>. Las reglas de la app (los <c>Motivo…</c>) se comprueban propuesta a propuesta
/// contra el perfil original, y la que rompe alguna se descarta suelta: solo el cuerpo de las secciones «## » (como en la F14a;
/// «Anadir» también tras su título), lo que pasaría <see cref="DocumentoPerfil.ValidarSeccion"/> también en NFKC, sin enlaces ni
/// bloques, y una «Cambiar» o «Quitar» por línea (la primera que vale). Cómo quedan varias aceptadas juntas no se mira aquí: lo
/// valida quien las aplica (b3), sobre las secciones como quedan.
/// </summary>
public static partial class SalidaMejorarPerfil
{
    /// <summary>Los topes del esquema.</summary>
    public const int MaximoPropuestas = 15, LargoTexto = 500;

    // En lenguaje llano: se enseñan tal cual en la lista de descartadas.
    public const string MotivoQuitarConTexto = "Dice que quita la línea, pero también trae un texto nuevo: no se sabe si quería quitarla o cambiarla.";
    public const string MotivoSinTexto = "No dice qué texto poner.";
    public const string MotivoIgual = "Deja la línea igual que está.";
    public const string MotivoVariasLineas = "El texto nuevo ocupa más de una línea.";
    public const string MotivoConNumero = "El texto nuevo lleva delante el número de la línea.";
    public const string MotivoFueraDeSecciones =
        "Cambia el título o la introducción del perfil, y la app solo cambia lo que hay dentro de cada sección.";
    public const string MotivoTitulo = "El texto nuevo se leería como el título de una sección.";
    public const string MotivoInvisibles = "El texto nuevo lleva letras o signos raros, o que no se ven.";
    public const string MotivoHaceTitulo = "Con la línea de al lado, el texto se leería como un título.";
    public const string MotivoDelimitadoresOEnlaces =
        "El texto nuevo lleva un enlace, una dirección web o signos que la app no acepta en una propuesta.";
    public const string MotivoBloque = "El texto nuevo lleva código o formato especial que cambiaría cómo se ve el resto de la sección.";
    public const string MotivoSinPorque = "No dice por qué.";
    public const string MotivoOtraEnLaLinea = "Ya hay otra propuesta que cambia o quita esa línea.";
    public const string MotivoRepetida = "Es igual que otra: añade lo mismo en el mismo sitio.";

    /// <summary>«Habla de la línea 40, pero el perfil solo tiene 18.»</summary>
    public static string MotivoFuera(int linea, int numeradas) =>
        $"Habla de la línea {linea.ToString(CultureInfo.InvariantCulture)}, pero el perfil solo tiene {numeradas.ToString(CultureInfo.InvariantCulture)}.";

    private static readonly string[] CamposSalida = ["propuestas"];
    private static readonly string[] CamposPropuesta = ["tipo", "linea", "despues", "porque"];

    private sealed record Cruda(TipoPropuestaPerfil Tipo, int Linea, string Despues, string Porque);

    /// <param name="perfil">El perfil del que salieron las líneas numeradas del prompt (<see cref="PromptMejorarPerfil.PerfilNumerado"/>).</param>
    /// <exception cref="ReglaNegocioException">La estructura no cumple el esquema.</exception>
    public static PropuestasValidadas Validar(JsonElement? salida, DocumentoPerfil perfil)
    {
        var crudas = Leer(salida);
        var numeradas = PromptMejorarPerfil.Numeradas(perfil);
        var validas = new List<(Cruda Cruda, string Seccion, string Porque)>();
        var descartadas = new List<PropuestaPerfilDescartada>();
        var tocadas = new HashSet<int>();
        var anadidas = new HashSet<(int, string)>();
        foreach (var cruda in crudas)
        {
            var porque = PlantillaPrompt.QuitarInvisibles(PlantillaPrompt.EnUnaLinea(cruda.Porque)).Trim();
            var motivo = Motivo(cruda, perfil, numeradas, out var seccion)
                ?? (porque.Length == 0 ? MotivoSinPorque
                    : cruda.Tipo != TipoPropuestaPerfil.Anadir && !tocadas.Add(cruda.Linea) ? MotivoOtraEnLaLinea
                    : cruda.Tipo == TipoPropuestaPerfil.Anadir && !anadidas.Add((cruda.Linea, cruda.Despues)) ? MotivoRepetida
                    : null);
            if (motivo is null) validas.Add((cruda, seccion!, porque));
            else descartadas.Add(new PropuestaPerfilDescartada(cruda.Linea, motivo));
        }
        // En el orden del perfil: en la misma línea, primero la que la cambia o la quita y luego las que añaden, en su orden.
        var propuestas = validas
            .OrderBy(v => v.Cruda.Linea).ThenBy(v => v.Cruda.Tipo == TipoPropuestaPerfil.Anadir ? 1 : 0)
            .Select((v, i) => new PropuestaPerfil(i + 1, v.Cruda.Tipo, v.Cruda.Linea, v.Seccion, perfil.Lineas[v.Cruda.Linea - 1].Texto,
                v.Cruda.Despues, v.Porque))
            .ToList();
        return new PropuestasValidadas(propuestas, descartadas);
    }

    /// <summary>Por qué no se puede aceptar (sin mirar las demás propuestas), o null si se puede; con la sección en la que cae.</summary>
    private static string? Motivo(Cruda p, DocumentoPerfil perfil, int numeradas, out string? seccion)
    {
        seccion = null;
        if (p.Linea > numeradas) return MotivoFuera(p.Linea, numeradas);
        var i = p.Linea - 1;
        var anadir = p.Tipo == TipoPropuestaPerfil.Anadir;
        // «Anadir» detrás del título de la sección va al principio de su cuerpo; las otras no pueden tocar el título.
        if (perfil.Secciones.LastOrDefault(s => s.LineaTitulo <= i) is not { } tramo || (!anadir && i == tramo.LineaTitulo))
            return MotivoFueraDeSecciones;
        seccion = tramo.Titulo;

        if (p.Tipo == TipoPropuestaPerfil.Quitar)
            return p.Despues.Length > 0 ? MotivoQuitarConTexto : HaceTitulo(Vecina(perfil, tramo, i - 1), Vecina(perfil, tramo, i + 1)) ? MotivoHaceTitulo : null;
        if (string.IsNullOrWhiteSpace(p.Despues)) return MotivoSinTexto;
        if (!anadir && p.Despues == perfil.Lineas[i].Texto) return MotivoIgual;
        if (p.Despues.Contains('\r') || p.Despues.Contains('\n')) return MotivoVariasLineas;
        // Uso privado, formato, selectores de variante…: nada que no se vea, aunque ValidarSeccion lo dejara pasar.
        if (PlantillaPrompt.QuitarInvisibles(p.Despues) != p.Despues) return MotivoInvisibles;
        // Lo demás, también en NFKC: «＃＃» o «ｈｔｔｐｓ：／／» en ancho completo cuentan como «##» y «https://».
        var comun = PlantillaPrompt.Nfkc(p.Despues);
        if (NumeroDeLinea().IsMatch(comun)) return MotivoConNumero;
        if (DelimitadorOEnlace().IsMatch(comun)) return MotivoDelimitadoresOEnlaces;
        try
        {
            DocumentoPerfil.ValidarSeccion(p.Despues);
            DocumentoPerfil.ValidarSeccion(comun);
        }
        catch (ValidacionException)
        {
            return comun.TrimStart(' ').StartsWith('#') ? MotivoTitulo : MotivoInvisibles;
        }
        if (Bloque().IsMatch(comun)) return MotivoBloque;
        var anterior = Vecina(perfil, tramo, anadir ? i : i - 1);
        return HaceTitulo(anterior, p.Despues) || HaceTitulo(p.Despues, Vecina(perfil, tramo, i + 1)) ? MotivoHaceTitulo : null;
    }

    /// <summary>El texto de la línea <paramref name="i"/> si es del cuerpo de la sección; null si es su título o de otra sección.</summary>
    private static string? Vecina(DocumentoPerfil perfil, TramoSeccion tramo, int i) =>
        i > tramo.LineaTitulo && i < tramo.Fin ? perfil.Lineas[i].Texto : null;

    /// <summary>Una raya debajo de una línea con texto: en Markdown, la vuelve título.</summary>
    private static bool HaceTitulo(string? arriba, string? abajo) =>
        arriba is not null && abajo is not null && !SintaxisPerfil.EsVacia(arriba) && DocumentoPerfil.RayaDeTitulo().IsMatch(abajo);

    private static List<Cruda> Leer(JsonElement? salida)
    {
        try
        {
            if (Interpretar(salida) is { } crudas) return crudas;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Un sustituto suelto en un texto: el lector de JSON no lo admite.
        }
        throw new ReglaNegocioException(MensajesEjecucion.SalidaNoValida);
    }

    private static List<Cruda>? Interpretar(JsonElement? salida)
    {
        if (salida is not { ValueKind: JsonValueKind.Object } objeto || SalidaRevisar.Campos(objeto, CamposSalida) is not { } campos
            || campos["propuestas"] is not { ValueKind: JsonValueKind.Array } lista || lista.GetArrayLength() > MaximoPropuestas)
            return null;
        var crudas = new List<Cruda>();
        foreach (var elemento in lista.EnumerateArray())
        {
            if (elemento.ValueKind != JsonValueKind.Object || SalidaRevisar.Campos(elemento, CamposPropuesta) is not { } c
                || c["tipo"].ValueKind != JsonValueKind.String || !Enum.GetNames<TipoPropuestaPerfil>().Contains(c["tipo"].GetString(), StringComparer.Ordinal)
                || c["linea"].ValueKind != JsonValueKind.Number || !c["linea"].TryGetInt32(out var linea) || linea < 1
                || Texto(c["despues"], 0) is not { } despues || Texto(c["porque"], 1) is not { } porque)
                return null;
            crudas.Add(new Cruda(Enum.Parse<TipoPropuestaPerfil>(c["tipo"].GetString()!), linea, despues, porque));
        }
        return crudas;
    }

    /// <summary>El texto si es una cadena de entre <paramref name="minimo"/> y <see cref="LargoTexto"/> caracteres Unicode.</summary>
    private static string? Texto(JsonElement elemento, int minimo) =>
        elemento.ValueKind == JsonValueKind.String && elemento.GetString() is { } texto
        && texto.EnumerateRunes().Count() is var largo && largo >= minimo && largo <= LargoTexto
            ? texto
            : null;

    // «12│ …» (o «12 │») copiado del prompt.
    [GeneratedRegex(@"^\s*\d+\s*│", RegexOptions.CultureInvariant)]
    private static partial Regex NumeroDeLinea();

    // Lo que podría cerrar o abrir un bloque del prompt la próxima vez, o llevar a otra web (una inyección lo pediría): cualquier
    // esquema con «:/», «www.», un enlace de Markdown, una etiqueta <a>, «mailto:» y «javascript:». «C#: .NET» o «9:30» no lo son.
    [GeneratedRegex(@"<<<|>>>|(?<![a-z0-9+.-])[a-z][a-z0-9+.-]*:/|(?<![\w@])www\.|\]\(|<\s*a(?![a-z0-9])|mailto:|javascript:",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DelimitadorOEnlace();

    // Una valla de código, un comentario o una etiqueta HTML al principio (hasta tres espacios): cambian cómo se lee lo de debajo.
    [GeneratedRegex(@"^ {0,3}(```|~~~|<!--|</?[a-z])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Bloque();
}
