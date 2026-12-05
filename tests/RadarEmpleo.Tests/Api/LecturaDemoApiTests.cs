using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// La demo de solo lectura (F13, PR 8a): las preparaciones se ven desde cualquier canal (<c>[LecturaAgentes]</c>) sin poder
/// lanzar nada, <c>/api/sistema/info</c> lo dice con <c>verPreparaciones</c>, y los documentos y la importación no cambian
/// nada (<c>[NoEnDemo]</c>). En Local, todo como antes: por el móvil las preparaciones siguen dando 403 y lo demás funciona.
/// </summary>
public sealed class LecturaDemoApiTests
{
    private static readonly DateTime Ahora = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
    private const string Semana = "Semana 2026-11-30 (30 nov - 6 dic)";

    /// <summary>El PDF de los datos de ejemplo, que la fábrica copia en la Curriculum temporal.</summary>
    private const string CvEjemplo = "Candidaturas/Semana 2026-11-02 (2 - 8 nov)/CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf";

    private sealed record Sembrado(int Candidatura, int Preparacion, int Documento);

    [Theory]
    [InlineData(CanalPeticion.Local, DisponibilidadAgentes.MensajeApagados)]
    [InlineData(CanalPeticion.Publico, DisponibilidadAgentes.MensajeSoloPc)]
    public async Task EnDemo_LasPreparacionesSeLeen_YLasOpcionesDePrepararNo(CanalPeticion canal, string motivoOpciones)
    {
        using var fabrica = new FabricaApi("Demo", canal: canal);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        var lista = await LeerAsync(await http.GetAsync($"/api/candidaturas/{s.Candidatura}/preparaciones"), HttpStatusCode.OK);
        var una = await LeerAsync(await http.GetAsync($"/api/preparaciones/{s.Preparacion}"), HttpStatusCode.OK);
        var activas = await LeerAsync(await http.GetAsync("/api/preparaciones?activas=true"), HttpStatusCode.OK);

        Assert.Equal(s.Preparacion, Assert.Single(lista.EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal(("Lista", "Lista", "Más corto", s.Documento),
            (una.GetProperty("estado").GetString(), una.GetProperty("veredicto").GetString(),
                Assert.Single(una.GetProperty("sugerencias").EnumerateArray()).GetString(),
                Assert.Single(una.GetProperty("documentos").EnumerateArray()).GetProperty("id").GetInt32()));
        Assert.Empty(activas.EnumerateArray());
        // Pasa el filtro y llega a la validación de siempre.
        await LeerAsync(await http.GetAsync("/api/preparaciones"), HttpStatusCode.BadRequest);
        // Las opciones solo sirven para lanzar: siguen cerradas.
        Assert.Equal(motivoOpciones, await ProhibidoAsync(await http.GetAsync($"/api/candidaturas/{s.Candidatura}/preparaciones/opciones")));
    }

    /// <summary>En Local, ver las preparaciones sigue pidiendo lo mismo que usarlas: el PC con los agentes encendidos.</summary>
    [Theory]
    [InlineData(CanalPeticion.Local, true, null)]
    [InlineData(CanalPeticion.Local, false, DisponibilidadAgentes.MensajeApagados)]
    [InlineData(CanalPeticion.Remoto, true, DisponibilidadAgentes.MensajeSoloPc)]
    [InlineData(CanalPeticion.Publico, true, DisponibilidadAgentes.MensajeSoloPc)]
    public async Task EnLocal_LasPreparacionesSoloSeLeenDesdeElPcConAgentes(CanalPeticion canal, bool agentes, string? motivo)
    {
        using var fabrica = new FabricaApi(canal: canal, agentes: agentes);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        foreach (var url in new[] { $"/api/candidaturas/{s.Candidatura}/preparaciones", $"/api/preparaciones/{s.Preparacion}", "/api/preparaciones?activas=true" })
        {
            using var respuesta = await http.GetAsync(url);
            if (motivo is null) Assert.Equal((url, HttpStatusCode.OK), (url, respuesta.StatusCode));
            else Assert.Equal((url, motivo), (url, await ProhibidoAsync(respuesta)));
        }
    }

    /// <summary>
    /// En la demo, <c>[LecturaAgentes]</c> solo deja leer: aunque se pusiera por error en un POST, ese daría 403. En Local,
    /// el motivo de siempre (aquí, los agentes apagados).
    /// </summary>
    [Theory]
    [InlineData("Demo", "GET", null)]
    [InlineData("Demo", "HEAD", null)]
    [InlineData("Demo", "POST", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Demo", "PUT", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Demo", "PATCH", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Demo", "DELETE", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Local", "GET", DisponibilidadAgentes.MensajeApagados)]
    public void MotivoLectura_EnDemoSoloGetYHead(string modo, string metodo, string? esperado)
    {
        using var fabrica = new FabricaApi(modo);
        using var ambito = fabrica.Services.CreateScope();
        var disponibilidad = ambito.ServiceProvider.GetRequiredService<DisponibilidadAgentes>();

        Assert.Equal(esperado, disponibilidad.MotivoLectura(new DefaultHttpContext { Request = { Method = metodo } }));
    }

    [Theory]
    [InlineData("Demo", CanalPeticion.Local, false, true)]
    [InlineData("Demo", CanalPeticion.Publico, false, true)]
    [InlineData("Local", CanalPeticion.Local, true, true)]
    [InlineData("Local", CanalPeticion.Local, false, false)]
    [InlineData("Local", CanalPeticion.Remoto, true, false)]
    [InlineData("Local", CanalPeticion.Publico, true, false)]
    public async Task SistemaInfo_VerPreparaciones(string modo, CanalPeticion canal, bool agentes, bool esperado)
    {
        using var fabrica = new FabricaApi(modo, canal: canal, agentes: agentes);
        using var http = fabrica.CreateClient();

        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info");

        // En la demo se ven, pero nunca se lanzan.
        Assert.Equal((esperado, esperado && modo == "Local"),
            (info.GetProperty("verPreparaciones").GetBoolean(), info.GetProperty("agentesDisponibles").GetBoolean()));
    }

    /// <summary>
    /// En la demo, los documentos y la importación son de solo lectura (pendiente A1 de la auditoría del PR 4): se ven la
    /// ficha, las sugerencias y el archivo, pero vincular, quitar, previsualizar e importar dan 403 sin tocar la BD.
    /// </summary>
    [Theory]
    [InlineData(CanalPeticion.Local)]
    [InlineData(CanalPeticion.Publico)]
    public async Task EnDemo_DocumentosEImportacion_SonDeSoloLectura(CanalPeticion canal)
    {
        using var fabrica = new FabricaApi("Demo", canal: canal);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);
        // La demo arranca sembrada: lo que cuenta es que no cambie nada.
        var antes = await ContarAsync(fabrica);

        var cambian = new (string Metodo, string Url, string Cuerpo)[]
        {
            ("POST", $"/api/candidaturas/{s.Candidatura}/documentos", $$"""{"rutaRelativa":"{{CvEjemplo}}","tipo":"Carta"}"""),
            ("DELETE", $"/api/documentos/{s.Documento}", ""),
            ("POST", "/api/importacion/tabla/previsualizar", ""),
            ("POST", "/api/importacion/lote/aplicar", $$"""{"origen":"Tabla","hashRegistro":"{{new string('a', 64)}}","claves":["x"]}""")
        };
        foreach (var (metodo, url, cuerpo) in cambian)
        {
            using var peticion = new HttpRequestMessage(new HttpMethod(metodo), url) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
            Assert.Equal((url, DisponibilidadAgentes.MensajeDemo), (url, await ProhibidoAsync(await http.SendAsync(peticion))));
        }

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/documentos/{s.Documento}/archivo")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/documentos/sugeridos?candidaturaId={s.Candidatura}")).StatusCode);
        Assert.Equal(antes, await ContarAsync(fabrica));
        await using var db = await BdAsync(fabrica);
        var documento = await db.Documentos.SingleAsync(d => d.CandidaturaId == s.Candidatura);
        Assert.Equal((s.Documento, CvEjemplo), (documento.Id, documento.RutaRelativa));
    }

    private static async Task<(int Candidaturas, int Documentos)> ContarAsync(FabricaApi fabrica)
    {
        await using var db = await BdAsync(fabrica);
        return (await db.Candidaturas.CountAsync(), await db.Documentos.CountAsync());
    }

    /// <summary>En Local, desde el móvil, quitar y vincular documentos y previsualizar la importación siguen funcionando.</summary>
    [Fact]
    public async Task EnLocal_PorElMovil_DocumentosEImportacionSiguen()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/documentos/{s.Documento}")).StatusCode);
        var vincular = await http.PostAsync($"/api/candidaturas/{s.Candidatura}/documentos",
            new StringContent($$"""{"rutaRelativa":"{{CvEjemplo}}"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, vincular.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/importacion/tabla/previsualizar", null)).StatusCode);
    }

    private static async Task<AppDbContext> BdAsync(FabricaApi fabrica) =>
        await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    /// <summary>Una candidatura con su preparación Lista (con una sugerencia del revisor) y el CV de ejemplo vinculado.</summary>
    private static async Task<Sembrado> SembrarAsync(FabricaApi fabrica)
    {
        await using var db = await BdAsync(fabrica);
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = "Acme Software", NombreNormalizado = "acme software" }, "Backend .NET",
            Ahora, Origen.Manual);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();

        var preparacion = Preparacion.Nueva(candidatura.Id, CvEjemplo, "NET", false, Semana, Ahora);
        preparacion.EmpezarRedaccion(Ahora);
        preparacion.PasarARevision(Ahora, null, null, null);
        preparacion.Aprobar(Ahora, """{"fallos":[],"sugerencias":["Más corto"]}""");
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();

        var documento = candidatura.VincularDocumento(TipoDocumento.CV, Path.GetFileName(CvEjemplo), CvEjemplo, OrigenDocumento.Preparacion, Ahora);
        documento.PreparacionId = preparacion.Id;
        await db.SaveChangesAsync();
        return new Sembrado(candidatura.Id, preparacion.Id, documento.Id);
    }

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage respuesta, HttpStatusCode codigo)
    {
        Assert.Equal(codigo, respuesta.StatusCode);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>El <c>detail</c> de un 403 (falla si no es un 403).</summary>
    private static async Task<string?> ProhibidoAsync(HttpResponseMessage respuesta) =>
        (await LeerAsync(respuesta, HttpStatusCode.Forbidden)).GetProperty("detail").GetString();
}
