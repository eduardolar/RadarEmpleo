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
/// nada (<c>[NoEnDemo]</c>). En Local, el móvil también lee las preparaciones (F12, D6; lo prueba <c>EsperanTuOkApiTests</c>)
/// y de los documentos solo ve el nombre (D7).
/// </summary>
public sealed class LecturaDemoApiTests
{
    private static readonly DateTime Ahora = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
    private const string Semana = "Semana 2026-11-30 (30 nov - 6 dic)";

    /// <summary>El PDF de los datos de ejemplo, que la fábrica copia en la Curriculum temporal.</summary>
    private const string CarpetaCvEjemplo = "Candidaturas/Semana 2026-11-02 (2 - 8 nov)";
    private const string CvEjemplo = CarpetaCvEjemplo + "/CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf";

    private sealed record Sembrado(int Candidatura, int Preparacion, int Documento);

    [Theory]
    [InlineData(CanalPeticion.Local, DisponibilidadAgentes.MensajeApagados)]
    [InlineData(CanalPeticion.Publico, DisponibilidadAgentes.MensajeSoloPc)]
    public async Task EnDemo_LasPreparacionesSeLeen_YLasOpcionesDePrepararNo(CanalPeticion canal, string motivoOpciones)
    {
        using var fabrica = new FabricaApi("Demo", canal: canal);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        var lista = await LeerAsync(await http.GetAsync($"/api/candidaturas/{s.Candidatura}/preparaciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        var una = await LeerAsync(await http.GetAsync($"/api/preparaciones/{s.Preparacion}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        var activas = await LeerAsync(await http.GetAsync("/api/preparaciones?activas=true", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal(s.Preparacion, Assert.Single(lista.EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal(("Lista", "Lista", "Más corto", s.Documento),
            (una.GetProperty("estado").GetString(), una.GetProperty("veredicto").GetString(),
                Assert.Single(una.GetProperty("sugerencias").EnumerateArray()).GetString(),
                Assert.Single(una.GetProperty("documentos").EnumerateArray()).GetProperty("id").GetInt32()));
        Assert.Empty(activas.EnumerateArray());
        // Pasa el filtro y llega a la validación de siempre.
        await LeerAsync(await http.GetAsync("/api/preparaciones", TestContext.Current.CancellationToken), HttpStatusCode.BadRequest);
        // Las opciones solo sirven para lanzar: siguen cerradas.
        Assert.Equal(motivoOpciones, await ProhibidoAsync(await http.GetAsync($"/api/candidaturas/{s.Candidatura}/preparaciones/opciones", TestContext.Current.CancellationToken)));
    }

    /// <summary>
    /// En Local, para ver las preparaciones solo cuenta el canal: el PC y el móvil las leen con los agentes encendidos o
    /// apagados (F12, D6); por otro canal, no.
    /// </summary>
    [Theory]
    [InlineData(CanalPeticion.Local, true, null)]
    [InlineData(CanalPeticion.Local, false, null)]
    [InlineData(CanalPeticion.Remoto, true, null)]
    [InlineData(CanalPeticion.Remoto, false, null)]
    [InlineData(CanalPeticion.Publico, true, DisponibilidadAgentes.MensajeSoloPc)]
    public async Task EnLocal_LasPreparacionesSeLeenDesdeElPcYDesdeElMovil_ConOSinAgentes(CanalPeticion canal, bool agentes, string? motivo)
    {
        using var fabrica = new FabricaApi(canal: canal, agentes: agentes);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        foreach (var url in new[] { $"/api/candidaturas/{s.Candidatura}/preparaciones", $"/api/preparaciones/{s.Preparacion}", "/api/preparaciones?activas=true" })
        {
            using var respuesta = await http.GetAsync(url, TestContext.Current.CancellationToken);
            if (motivo is null) Assert.Equal((url, HttpStatusCode.OK), (url, respuesta.StatusCode));
            else Assert.Equal((url, motivo), (url, await ProhibidoAsync(respuesta)));
        }
    }

    /// <summary>
    /// En la demo, <c>[LecturaAgentes]</c> solo deja leer: aunque se pusiera por error en un POST, ese daría 403. En Local,
    /// leer desde el PC vale con los agentes apagados, y lo demás tiene el motivo de siempre (aquí, los agentes apagados).
    /// </summary>
    [Theory]
    [InlineData("Demo", "GET", null)]
    [InlineData("Demo", "HEAD", null)]
    [InlineData("Demo", "POST", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Demo", "PUT", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Demo", "PATCH", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Demo", "DELETE", DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Local", "GET", null)]
    [InlineData("Local", "POST", DisponibilidadAgentes.MensajeApagados)]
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
    [InlineData("Local", CanalPeticion.Local, false, true)]
    [InlineData("Local", CanalPeticion.Remoto, true, true)]
    [InlineData("Local", CanalPeticion.Remoto, false, true)]
    [InlineData("Local", CanalPeticion.Publico, true, false)]
    public async Task SistemaInfo_VerPreparaciones(string modo, CanalPeticion canal, bool agentes, bool esperado)
    {
        using var fabrica = new FabricaApi(modo, canal: canal, agentes: agentes);
        using var http = fabrica.CreateClient();

        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);

        // En la demo y desde el móvil se ven, pero nunca se lanzan.
        Assert.Equal((esperado, agentes && modo == "Local" && canal == CanalPeticion.Local),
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
        // La demo ya arranca con sus datos inventados (SembradorDemo): se compara con lo que había antes.
        (int Candidaturas, int Documentos) antes;
        await using (var dbAntes = await BdAsync(fabrica))
            antes = (await dbAntes.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await dbAntes.Documentos.CountAsync(cancellationToken: TestContext.Current.CancellationToken));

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
            Assert.Equal((url, DisponibilidadAgentes.MensajeDemo), (url, await ProhibidoAsync(await http.SendAsync(peticion, TestContext.Current.CancellationToken))));
        }

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/documentos/{s.Documento}/archivo", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/documentos/sugeridos?candidaturaId={s.Candidatura}", TestContext.Current.CancellationToken)).StatusCode);
        var ficha = await LeerAsync(await http.GetAsync($"/api/candidaturas/{s.Candidatura}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        Assert.Equal(CvEjemplo, Assert.Single(ficha.GetProperty("documentos").EnumerateArray()).GetProperty("rutaRelativa").GetString());
        await using var db = await BdAsync(fabrica);
        var documento = await db.Documentos.SingleAsync(d => d.Id == s.Documento, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((antes, CvEjemplo),
            ((await db.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.Documentos.CountAsync(cancellationToken: TestContext.Current.CancellationToken)), documento.RutaRelativa));
    }

    /// <summary>
    /// En Local, desde el móvil, de los documentos solo se ve el nombre (D7 de la F12): la ficha los lista sin ruta ni
    /// carpeta, y el archivo, las sugerencias, quitar y vincular dan 403 sin tocar la BD. Desde el PC, todo. La importación
    /// sigue por los dos canales.
    /// </summary>
    [Theory]
    [InlineData(CanalPeticion.Local)]
    [InlineData(CanalPeticion.Remoto)]
    public async Task EnLocal_DesdeElMovil_DeLosDocumentosSoloSeVeElNombre(CanalPeticion canal)
    {
        using var fabrica = new FabricaApi(canal: canal);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        var ficha = await LeerAsync(await http.GetAsync($"/api/candidaturas/{s.Candidatura}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        var vinculado = Assert.Single(ficha.GetProperty("documentos").EnumerateArray());
        // Desde el móvil, sin la ruta ni la carpeta: solo el nombre.
        (string? Ruta, string? Carpeta) esperado = canal == CanalPeticion.Local ? (CvEjemplo, CarpetaCvEjemplo) : (null, null);
        Assert.Equal((s.Documento, "CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf", esperado.Ruta, esperado.Carpeta),
            (vinculado.GetProperty("id").GetInt32(), vinculado.GetProperty("nombreArchivo").GetString(),
             vinculado.GetProperty("rutaRelativa").GetString(), vinculado.GetProperty("carpeta").GetString()));

        using var archivo = await http.GetAsync($"/api/documentos/{s.Documento}/archivo", TestContext.Current.CancellationToken);
        using var sugeridos = await http.GetAsync($"/api/documentos/sugeridos?candidaturaId={s.Candidatura}", TestContext.Current.CancellationToken);
        using var quitar = await http.DeleteAsync($"/api/documentos/{s.Documento}", TestContext.Current.CancellationToken);
        using var vincular = await http.PostAsync($"/api/candidaturas/{s.Candidatura}/documentos",
            new StringContent($$"""{"rutaRelativa":"{{CvEjemplo}}"}""", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        if (canal == CanalPeticion.Local)
        {
            Assert.Equal((HttpStatusCode.OK, "application/pdf", HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.Created),
                (archivo.StatusCode, archivo.Content.Headers.ContentType?.MediaType, sugeridos.StatusCode, quitar.StatusCode, vincular.StatusCode));
        }
        else
        {
            foreach (var (nombre, respuesta) in new[] { ("archivo", archivo), ("sugeridos", sugeridos), ("quitar", quitar), ("vincular", vincular) })
            {
                Assert.Equal((nombre, "application/problem+json"), (nombre, respuesta.Content.Headers.ContentType?.MediaType));
                Assert.Equal((nombre, DisponibilidadAgentes.MensajeSoloElPc), (nombre, await ProhibidoAsync(respuesta)));
            }
            // El que había sigue en la ficha y vincular no ha creado ninguno.
            await using var db = await BdAsync(fabrica);
            Assert.Equal([s.Documento], await db.Documentos.Where(d => d.CandidaturaId == s.Candidatura).Select(d => d.Id)
                .ToListAsync(TestContext.Current.CancellationToken));
        }
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/importacion/tabla/previsualizar", null, TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>
    /// Un canal sin marca no pasa de la guardia de canales: el archivo, las sugerencias, quitar y vincular dan su 403 y el
    /// documento sigue en la ficha.
    /// </summary>
    [Fact]
    public async Task EnLocal_PorUnCanalDesconocido_LosDocumentosDan403()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Desconocido);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        using var vincular = new HttpRequestMessage(HttpMethod.Post, $"/api/candidaturas/{s.Candidatura}/documentos")
        {
            Content = new StringContent($$"""{"rutaRelativa":"{{CvEjemplo}}"}""", Encoding.UTF8, "application/json")
        };
        var peticiones = new[]
        {
            new HttpRequestMessage(HttpMethod.Get, $"/api/documentos/{s.Documento}/archivo"),
            new HttpRequestMessage(HttpMethod.Get, $"/api/documentos/sugeridos?candidaturaId={s.Candidatura}"),
            new HttpRequestMessage(HttpMethod.Delete, $"/api/documentos/{s.Documento}"),
            vincular
        };
        foreach (var peticion in peticiones)
        {
            using (peticion)
            {
                var url = $"{peticion.Method} {peticion.RequestUri}";
                Assert.Equal((url, GuardiaCanalesMiddleware.MensajeCanalNoPermitido),
                    (url, await ProhibidoAsync(await http.SendAsync(peticion, TestContext.Current.CancellationToken))));
            }
        }
        await using var db = await BdAsync(fabrica);
        Assert.Equal([s.Documento], await db.Documentos.Where(d => d.CandidaturaId == s.Candidatura).Select(d => d.Id)
            .ToListAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Por el remoto, vincular da 403 antes de leer el cuerpo: con un formulario o texto plano, 403 y no 415 (el filtro es
    /// de autorización), y no se crea nada.
    /// </summary>
    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task DesdeElMovil_VincularConUnCuerpoQueNoEsJson_Da403(string tipo)
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        var s = await SembrarAsync(fabrica);

        using var respuesta = await http.PostAsync($"/api/candidaturas/{s.Candidatura}/documentos",
            new StringContent("rutaRelativa=Candidaturas/otro.pdf", Encoding.UTF8, tipo), TestContext.Current.CancellationToken);

        Assert.Equal(DisponibilidadAgentes.MensajeSoloElPc, await ProhibidoAsync(respuesta));
        await using var db = await BdAsync(fabrica);
        Assert.Equal([s.Documento], await db.Documentos.Where(d => d.CandidaturaId == s.Candidatura).Select(d => d.Id)
            .ToListAsync(TestContext.Current.CancellationToken));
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
