using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// Lo que siembra <see cref="SembradorAgentesDemo"/> (F13, PR 6): las preparaciones Lista, ConFallos y Error con su informe y
/// sus documentos con el hash correcto, las ejecuciones de ejemplo y unas propuestas de perfil que no salen como «el perfil
/// ha cambiado». Con el reloj fijo, una BD en memoria y carpetas temporales.
/// </summary>
public sealed class SembradorAgentesDemoTests : ArnesSqliteTests, IDisposable
{
    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-agentes-demo-{Guid.NewGuid():N}")).FullName;

    private string Curriculum => Path.Combine(_raiz, "Curriculum");

    private SembradorDemo Sembrador()
    {
        var opciones = new OpcionesDemo(true, Curriculum, FabricaApi.CarpetaDatosEjemplo, Path.Combine(_raiz, "radar-demo.db"));
        return new SembradorDemo(Factory, Reloj, opciones, new PreparadorCarpetaDemo(opciones));
    }

    [Fact]
    public async Task LaPreparacionLista_TieneSuInformeCompleto_YSusPdfConElHashCorrecto()
    {
        Reloj.AhoraUtc = new DateTime(2026, 12, 2, 7, 0, 0, DateTimeKind.Utc);
        await Sembrador().SembrarAsync();

        await using var db = CreateContext();
        var preparaciones = await db.Preparaciones.Include(p => p.Candidatura).ThenInclude(c => c.Empresa).Include(p => p.Documentos)
            .OrderBy(p => p.Id).ToListAsync();
        Assert.Equal([("Pinar Cloud", EstadoPreparacion.Lista), ("Marea Fintech", EstadoPreparacion.ConFallos), ("Nubeclara Software", EstadoPreparacion.Error)],
            preparaciones.Select(p => (p.Candidatura.Empresa.Nombre, p.Estado)));
        Assert.All(preparaciones, p => Assert.Equal((SembradorAgentesDemo.CvPartida, "Semana 2026-11-30 (30 nov - 6 dic)"), (p.CvPartidaRuta, p.CarpetaSemana)));
        Assert.True(File.Exists(Path.Combine(Curriculum, SembradorAgentesDemo.CvPartida)));

        var lista = preparaciones[0];
        Assert.Equal((VeredictoRevision.Lista, 0, 0.58m, (string?)null), (lista.Veredicto, lista.Vuelta, lista.CosteUsd, lista.Error));
        var informe = InformePreparacion.Leer(lista.InformeRevisorJson)!;
        Assert.Empty(informe.Fallos);
        Assert.Equal(["Se podría citar el proyecto de Azure Functions del portfolio de ejemplo en el resumen."], informe.Sugerencias);
        Assert.Equal([new AvisoAMano(TipoDocumento.CV, "contacto", "El enlace del portfolio es de ejemplo: cámbialo por el tuyo antes de enviar.")],
            informe.RevisarAMano);
        Assert.Equal("[\"Resumen orientado a .NET y a la nube.\",\"Proyecto de ejemplo con Azure Functions el primero.\"]", lista.CambiosJson);

        // Los dos PDF, en la carpeta de la semana, en la ficha y en la preparación, con el hash de lo que hay en el disco.
        Assert.Equal(["Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/CV_Ejemplo_Persona_NET_PinarCloud.pdf",
                "Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/Carta_Presentacion_Ejemplo_Persona_PinarCloud.pdf"],
            lista.Documentos.OrderBy(d => d.Id).Select(d => d.RutaRelativa));
        Assert.All(lista.Documentos, d =>
        {
            Assert.Equal((OrigenDocumento.Preparacion, true, lista.CandidaturaId), (d.Origen, d.Vigente, d.CandidaturaId));
            Assert.Equal(TextoCurriculum.Hash(File.ReadAllBytes(Path.Combine(Curriculum, d.RutaRelativa))), d.HashSha256);
        });

        var conFallos = preparaciones[1];
        Assert.Equal((2, VeredictoRevision.Corregir, false), (conFallos.Vuelta, conFallos.Veredicto, conFallos.FallosDeReglas));
        Assert.Equal("Quita «experiencia en banca» del resumen.", Assert.Single(InformePreparacion.Leer(conFallos.InformeRevisorJson)!.Fallos).Arreglo);
        Assert.Empty(conFallos.Documentos);

        var error = preparaciones[2];
        Assert.Equal(("Claude tardó demasiado en redactar el CV. Reinténtalo.", EstadoPreparacion.Redactando, true),
            (error.Error, error.EstadoAlFallar, error.PuedeReintentar));
        Assert.Empty(error.Documentos);
    }

    [Fact]
    public async Task LasEjecuciones_TerminanBien_ConSuResultado_YLasPropuestasNoSalenComoPerfilCambiado()
    {
        await Sembrador().SembrarAsync();

        await using var db = CreateContext();
        var ejecuciones = await db.EjecucionesAgente.Include(e => e.Candidatura).ThenInclude(c => c!.Empresa).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal([(TareaAgente.AnalizarEncaje, "Nubeclara Software"), (TareaAgente.AnalizarEncaje, "Atalaya Datos"),
                (TareaAgente.Rastreo, null), (TareaAgente.MejorarPerfil, null)],
            ejecuciones.Select(e => (e.Tarea, e.Candidatura?.Empresa.Nombre)));
        Assert.All(ejecuciones, e => Assert.Equal((EstadoEjecucion.Ok, false, false), (e.Estado, e.PerfilCambiado, e.RegistroCambiado)));
        Assert.Equal($"{{\"candidaturaId\":{ejecuciones[0].CandidaturaId}}}", ejecuciones[0].ParametrosJson);
        // Como lo guarda el manejador (los enumerados como texto) y se lee igual.
        var opciones = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        Assert.StartsWith("{\"encaje\":\"Medio\",", ejecuciones[1].ResultadoJson);
        Assert.Equal(new ResultadoAnalisisEncaje(Encaje.Medio, "Piden dos años con SQL Server.",
                "**Oferta inventada para la demo.**\n\n- Puesto: C# y SQL Server.\n- Modalidad: híbrido en Madrid.\n- Pega: la experiencia con SQL Server."),
            JsonSerializer.Deserialize<ResultadoAnalisisEncaje>(ejecuciones[1].ResultadoJson!, opciones));

        // Las propuestas valen con el perfil de la demo tal cual (es lo que compara PropuestasPerfilService) y su «antes» es
        // la línea del perfil.
        var guardadas = ManejadorMejorarPerfil.LeerGuardado(ejecuciones[3].ResultadoJson)!;
        Assert.Equal(await new LectorCurriculum(new RutasCurriculum(Curriculum)).LeerHashAsync(ArchivoVigilado.Perfil), guardadas.HashPerfil);
        var lineas = File.ReadAllLines(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil));
        Assert.All(guardadas.Propuestas, p => Assert.Equal(lineas[p.Linea - 1], p.Antes));
        Assert.Equal([1, 2, 3], guardadas.Propuestas.Select(p => p.Id));
        Assert.Null(guardadas.Aplicadas);
    }

    /// <summary>
    /// Por el canal público de la demo: la preparación Lista se lee entera por <c>GET /api/preparaciones/{id}</c> y su PDF se
    /// abre por <c>/api/documentos/{id}/archivo</c>; las propuestas (que la API solo da al PC) no salen como «el perfil ha cambiado».
    /// </summary>
    [Fact]
    public async Task EnLaApiDeLaDemo_LaPreparacionSeLeeEntera_SuPdfSeAbre_YLasPropuestasValen()
    {
        using var demo = new FabricaApi("Demo", canal: CanalPeticion.Publico);
        using var http = demo.CreateClient();

        var respuesta = await http.GetAsync("/api/preparaciones/1");
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var lista = (await respuesta.Content.ReadFromJsonAsync<PreparacionDto>(FabricaApi.Json))!;
        Assert.Equal((EstadoPreparacion.Lista, VeredictoRevision.Lista, 2), (lista.Estado, lista.Veredicto, lista.Documentos.Count));
        Assert.Equal(["Se podría citar el proyecto de Azure Functions del portfolio de ejemplo en el resumen."], lista.Sugerencias);
        Assert.Equal([new AvisoAManoDto(TipoDocumento.CV, "contacto", "El enlace del portfolio es de ejemplo: cámbialo por el tuyo antes de enviar.")],
            lista.RevisarAMano);
        Assert.Equal(["Resumen orientado a .NET y a la nube.", "Proyecto de ejemplo con Azure Functions el primero."], lista.Cambios);
        Assert.Equal(["Las prácticas con APIs REST cubren la parte de integraciones."], lista.Puentes);
        Assert.Equal(["¿La oferta pide carné de conducir? No lo dice."], lista.Dudas);
        Assert.All(lista.Documentos, d => Assert.StartsWith("Candidaturas/Semana ", d.RutaRelativa));

        var cv = lista.Documentos.Single(d => d.Tipo == TipoDocumento.CV);
        using var pdf = await http.GetAsync($"/api/documentos/{cv.Id}/archivo");
        Assert.Equal((HttpStatusCode.OK, "application/pdf"), (pdf.StatusCode, pdf.Content.Headers.ContentType?.MediaType));
        Assert.Equal(File.ReadAllBytes(Path.Combine(FabricaApi.CarpetaDatosEjemplo, PreparadorCarpetaDemo.CvDeEjemplo)), await pdf.Content.ReadAsByteArrayAsync());

        using var ambito = demo.Services.CreateScope();
        var propuestas = (await ambito.ServiceProvider.GetRequiredService<PropuestasPerfilService>().ObtenerAsync(null, null))!;
        Assert.Equal((false, true, (string?)null, 3), (propuestas.PerfilCambiado, propuestas.Aplicables, propuestas.MotivoNoAplicables, propuestas.Propuestas.Count));
    }

    public new void Dispose()
    {
        base.Dispose();
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal: ya lo limpiará el sistema */ }
    }
}
