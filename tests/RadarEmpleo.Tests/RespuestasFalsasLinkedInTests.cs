using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Documentos;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las respuestas del ejecutor falso de la F16 (<c>datos-ejemplo/agentes/mejorar-linkedin.json</c> y
/// <c>mensaje-reclutador.json</c>): caben en su esquema, no pasan del presupuesto y sus frases de apoyo están letra a letra
/// en el CV de plantilla o en el perfil de ejemplo (todo inventado), salvo la propuesta que está para que la app la descarte.
/// </summary>
public class RespuestasFalsasLinkedInTests
{
    private static JsonDocument Ejemplo(string nombre) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "agentes", nombre + ".json")));

    private static JsonElement Esquema(DefinicionTarea definicion) => JsonDocument.Parse(Prompts.Esquema(definicion)).RootElement;

    /// <summary>El texto del CV de plantilla de <c>datos-ejemplo</c> y el perfil de ejemplo: las fuentes de los apoyos.</summary>
    private static string Fuentes()
    {
        using var docx = File.OpenRead(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "Candidaturas", "plantillas", "CV_Ejemplo_Persona_NET_Plantilla.docx"));
        var cv = string.Join("\n", LectorDocx.Tramos(docx).Tramos.Select(t => t.Texto));
        return cv + "\n" + File.ReadAllText(FabricaApi.RutaPerfilEjemplo);
    }

    [Fact]
    public void MejorarLinkedIn_CabeEnElEsquemaYSusApoyosEstanEnElCvOEnElPerfil()
    {
        using var ejemplo = Ejemplo("mejorar-linkedin");
        var raiz = ejemplo.RootElement;
        var salida = raiz.GetProperty("salida");

        Assert.Equal("Ok", raiz.GetProperty("modo").GetString());
        Assert.InRange(raiz.GetProperty("costeUsd").GetDecimal(), 0.01m, DefinicionesTareas.MejorarLinkedIn.PresupuestoUsd);
        Assert.Empty(ValidadorEsquema.Errores(Esquema(DefinicionesTareas.MejorarLinkedIn), salida));

        var propuestas = salida.GetProperty("propuestas").EnumerateArray().ToList();
        Assert.Equal(["Titular", "AcercaDe", "Aptitud", "Aptitud"], propuestas.Select(p => p.GetProperty("apartado").GetString()));
        // Cada «después», dentro del largo de LinkedIn de su apartado (el esquema solo pone el mayor).
        Assert.All(propuestas, p => Assert.InRange(p.GetProperty("despues").GetString()!.Length, 1, LargoDe(p.GetProperty("apartado").GetString()!)));
        var fuentes = Fuentes();
        Assert.All(propuestas.SelectMany(p => p.GetProperty("apoyos").EnumerateArray()), apoyo => Assert.Contains(apoyo.GetString()!, fuentes));
        // La última trae una cifra que no está en ninguna fuente: es la que la app tiene que descartar.
        Assert.Equal("Azure (2 años)", propuestas[^1].GetProperty("despues").GetString());
        Assert.DoesNotContain("2 años", fuentes);
    }

    [Fact]
    public void MensajeReclutador_CabeEnElEsquemaSaludaSinNombreYSusApoyosEstanEnElCvOEnElPerfil()
    {
        using var ejemplo = Ejemplo("mensaje-reclutador");
        var raiz = ejemplo.RootElement;
        var salida = raiz.GetProperty("salida");

        Assert.Equal("Ok", raiz.GetProperty("modo").GetString());
        Assert.InRange(raiz.GetProperty("costeUsd").GetDecimal(), 0.01m, DefinicionesTareas.MensajeReclutador.PresupuestoUsd);
        Assert.Empty(ValidadorEsquema.Errores(Esquema(DefinicionesTareas.MensajeReclutador), salida));
        Assert.StartsWith("Hola: ", salida.GetProperty("nota").GetString());
        Assert.StartsWith("Hola:\n", salida.GetProperty("mensaje").GetString());
        var fuentes = Fuentes();
        Assert.All(salida.GetProperty("apoyos").EnumerateArray(), apoyo => Assert.Contains(apoyo.GetString()!, fuentes));
    }

    private static int LargoDe(string apartado) => apartado switch
    {
        "Titular" => LimitesLinkedIn.LargoTitular,
        "AcercaDe" => LimitesLinkedIn.LargoAcercaDe,
        "Aptitud" => LimitesLinkedIn.LargoAptitud,
        _ => LimitesLinkedIn.LargoTextoPuesto
    };
}
