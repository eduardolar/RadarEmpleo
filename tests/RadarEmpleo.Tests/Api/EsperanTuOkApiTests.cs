using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// F12, PR 4: <c>GET /api/envios</c>, «Esperan tu OK» en <c>GET /api/panel/hoy</c> y las preparaciones en lectura desde el
/// móvil (D6). Por el remoto, con el token del móvil se lee (sin rutas de Curriculum, sin el correo y sin citas de los
/// documentos: D7) y nada cambia; sin token, 401. Datos inventados.
/// </summary>
public sealed class EsperanTuOkApiTests
{
    private static readonly DateTime Ahora = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
    private const string Semana = "Semana 2026-11-30 (30 nov - 6 dic)";
    private const string CvPartida = "Candidaturas/Semana 2026-11-23 (23-29 nov)/CV_Persona_Ejemplo_NET.docx";
    private const string CvPdf = "Candidaturas/" + Semana + "/CV_Persona_Ejemplo_NET_Acme.pdf";
    private const string Cita = "Programador sénior con diez años de C#";

    /// <summary>Lo que dice un fallo que ha visto cambiar la carpeta Curriculum: nombra el archivo con su ruta.</summary>
    private static readonly string MensajeConRuta = FotoCurriculum.Mensaje([CvPdf]);

    /// <summary>Lo único que lleva cada envío de las listas.</summary>
    private static readonly string[] CamposResumen = ["id", "candidaturaId", "empresa", "puesto", "canal", "estado", "fechaEstado"];

    private static async Task<AppDbContext> BdAsync(FabricaApi fabrica) =>
        await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    /// <summary>Un envío en cada estado, cada uno de su empresa («Empresa EsperaTuOk»…), todos del día anterior.</summary>
    private static async Task<Dictionary<EstadoEnvio, int>> SembrarEnviosAsync(FabricaApi fabrica)
    {
        await using var db = await BdAsync(fabrica);
        var ids = new Dictionary<EstadoEnvio, int>();
        foreach (var estado in Enum.GetValues<EstadoEnvio>())
            ids[estado] = await EnviosDePrueba.SembrarAsync(db, $"Empresa {estado}", estado, Ahora.AddDays(-1).AddMinutes((int)estado));
        return ids;
    }

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage respuesta, HttpStatusCode codigo)
    {
        Assert.Equal(codigo, respuesta.StatusCode);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static IEnumerable<int> Ids(JsonElement lista) => lista.EnumerateArray().Select(e => e.GetProperty("id").GetInt32());

    [Fact]
    public async Task GetEnvios_FiltraPorEstado_YCadaUnoSoloLlevaElResumen()
    {
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient();
        var ids = await SembrarEnviosAsync(fabrica);

        var todos = await LeerAsync(await http.GetAsync("/api/envios", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        var sinConfirmar = await LeerAsync(await http.GetAsync("/api/envios?estado=SinConfirmar", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        // Del último en cambiar de estado al primero.
        Assert.Equal(Enum.GetValues<EstadoEnvio>().Reverse().Select(e => ids[e]), Ids(todos));
        var uno = Assert.Single(sinConfirmar.EnumerateArray());
        Assert.Equal(CamposResumen, uno.EnumerateObject().Select(p => p.Name));
        Assert.Equal((ids[EstadoEnvio.SinConfirmar], "Empresa SinConfirmar", "Backend .NET", "Correo", "SinConfirmar"),
            (uno.GetProperty("id").GetInt32(), uno.GetProperty("empresa").GetString(), uno.GetProperty("puesto").GetString(),
                uno.GetProperty("canal").GetString(), uno.GetProperty("estado").GetString()));
    }

    [Fact]
    public async Task GetEnvios_Desde_EsDesdeLaMedianocheDeMadrid()
    {
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient();
        int justo;
        await using (var db = await BdAsync(fabrica))
        {
            // El 02/12/2026 empieza en Madrid el 01/12 a las 23:00 UTC.
            await EnviosDePrueba.SembrarAsync(db, "Antes Ejemplo", EstadoEnvio.Enviada, new DateTime(2026, 12, 1, 22, 59, 0, DateTimeKind.Utc));
            justo = await EnviosDePrueba.SembrarAsync(db, "Justo Ejemplo", EstadoEnvio.Enviada, new DateTime(2026, 12, 1, 23, 0, 0, DateTimeKind.Utc));
        }

        var lista = await LeerAsync(await http.GetAsync("/api/envios?desde=2026-12-02", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal([justo], Ids(lista));
    }

    [Theory]
    [InlineData("desde=ayer", "desde", "El valor «ayer» no es válido.")]
    [InlineData("estado=Nada", "estado", "El valor «Nada» no es válido.")]
    public async Task GetEnvios_ConUnFiltroQueNoVale_400EnEspanol(string query, string campo, string detalle)
    {
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient();

        var problema = await LeerAsync(await http.GetAsync($"/api/envios?{query}", TestContext.Current.CancellationToken), HttpStatusCode.BadRequest);

        Assert.Equal(detalle, problema.GetProperty("detail").GetString());
        Assert.Equal([campo], problema.GetProperty("errors").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task PorElMovil_ConToken_ElPanelTraeSoloLosQueEsperanTuOk_YNadaDelCorreo()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        var ids = await SembrarEnviosAsync(fabrica);

        using var panel = await http.GetAsync("/api/panel/hoy", TestContext.Current.CancellationToken);
        using var lista = await http.GetAsync("/api/envios", TestContext.Current.CancellationToken);

        var esperan = (await LeerAsync(panel, HttpStatusCode.OK)).GetProperty("esperanTuOk");
        Assert.Equal([ids[EstadoEnvio.EsperaTuOk], ids[EstadoEnvio.NecesitaTuAyuda], ids[EstadoEnvio.LoTerminasTu], ids[EstadoEnvio.SinConfirmar]],
            Ids(esperan));
        Assert.All(esperan.EnumerateArray(), e => Assert.Equal(CamposResumen, e.EnumerateObject().Select(p => p.Name)));
        Assert.Equal(Enum.GetValues<EstadoEnvio>().Length, Ids(await LeerAsync(lista, HttpStatusCode.OK)).Count());
        foreach (var respuesta in new[] { panel, lista })
        {
            var texto = await respuesta.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            foreach (var secreto in new[] { "Texto del correo", "rrhh@empresa.example", "persona@outlook.example", "CV_Persona_Ejemplo", "Candidaturas/" })
                Assert.DoesNotContain(secreto, texto);
        }
    }

    [Theory]
    [InlineData("/api/envios")]
    [InlineData("/api/panel/hoy")]
    [InlineData("/api/preparaciones/1")]
    [InlineData("/api/candidaturas/1/preparaciones")]
    public async Task PorElMovil_SinToken_401(string url)
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto, movilVinculado: false);
        using var http = fabrica.CreateClient();

        var problema = await LeerAsync(await http.GetAsync(url, TestContext.Current.CancellationToken), HttpStatusCode.Unauthorized);

        Assert.Equal((CodigosMovil.NoVinculado, TokenMovilMiddleware.Mensaje),
            (problema.GetProperty("codigo").GetString(), problema.GetProperty("detail").GetString()));
    }

    // ---------------------------------------------------------------- preparaciones en lectura (D6)

    /// <summary>
    /// Una candidatura con su preparación ConFallos (un fallo del revisor con su cita; luego, una «Volver a revisar» que falló
    /// con <see cref="MensajeConRuta"/>) y el CV en PDF vinculado.
    /// </summary>
    private static async Task<(int Candidatura, int Preparacion)> PreparacionConFallosAsync(FabricaApi fabrica)
    {
        await using var db = await BdAsync(fabrica);
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = "Acme Software", NombreNormalizado = "acme software" }, "Backend .NET",
            Ahora, Origen.Manual);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();

        var informe = new InformePreparacion([new FalloCandidatura(TipoDocumento.CV, "p1.t1", Cita, "No lo dice el CV de partida.", "Quítalo.")], [])
            .Serializar();
        var preparacion = Preparacion.Nueva(candidatura.Id, CvPartida, "NET", false, Semana, Ahora);
        preparacion.EmpezarRedaccion(Ahora);
        preparacion.PasarARevision(Ahora, null, null, null);
        while (preparacion.AnotarFallos(Ahora, informe) == EstadoPreparacion.Corrigiendo) preparacion.PasarARevision(Ahora, null, null, null);
        preparacion.VolverARevisar(Ahora);
        preparacion.Fallar(Ahora, MensajeConRuta);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();

        var documento = candidatura.VincularDocumento(TipoDocumento.CV, Path.GetFileName(CvPdf), CvPdf, OrigenDocumento.Preparacion, Ahora);
        documento.PreparacionId = preparacion.Id;
        await db.SaveChangesAsync();
        return (candidatura.Id, preparacion.Id);
    }

    /// <summary>Lo que se ve de la preparación: la ruta del CV de partida, el documento, la cita del fallo y las acciones.</summary>
    private static (string?, string?, string?, string?, string?, bool, bool, bool, bool) Vista(JsonElement p)
    {
        var documento = Assert.Single(p.GetProperty("documentos").EnumerateArray());
        var fallo = Assert.Single(p.GetProperty("fallos").EnumerateArray());
        return (p.GetProperty("cvPartidaRuta").GetString(), documento.GetProperty("rutaRelativa").GetString(),
            documento.GetProperty("carpeta").GetString(), documento.GetProperty("nombreArchivo").GetString(), fallo.GetProperty("cita").GetString(),
            p.GetProperty("puedeCancelar").GetBoolean(), p.GetProperty("puedeReintentar").GetBoolean(),
            p.GetProperty("puedeUsarIgualmente").GetBoolean(), p.GetProperty("puedeVolverARevisar").GetBoolean());
    }

    [Fact]
    public async Task PorElMovil_LasPreparacionesSeLeen_SinRutasNiCitas_YSinAcciones()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto, agentes: true);
        using var http = fabrica.CreateClient();
        var (candidatura, id) = await PreparacionConFallosAsync(fabrica);

        var una = await LeerAsync(await http.GetAsync($"/api/preparaciones/{id}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        var lista = await LeerAsync(await http.GetAsync($"/api/candidaturas/{candidatura}/preparaciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        var activas = await LeerAsync(await http.GetAsync("/api/preparaciones?activas=true", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        var esperada = ("CV_Persona_Ejemplo_NET.docx", "CV_Persona_Ejemplo_NET_Acme.pdf", "", "CV_Persona_Ejemplo_NET_Acme.pdf", (string?)null,
            false, false, false, false);
        Assert.Equal(esperada, Vista(una));
        Assert.Equal(esperada, Vista(Assert.Single(lista.EnumerateArray())));
        Assert.Empty(activas.EnumerateArray());
        // Lo demás de la preparación sí va: estado, veredicto, el problema del fallo.
        Assert.Equal(("ConFallos", "Corregir", "No lo dice el CV de partida."),
            (una.GetProperty("estado").GetString(), una.GetProperty("veredicto").GetString(),
                Assert.Single(una.GetProperty("fallos").EnumerateArray()).GetProperty("problema").GetString()));
        // El aviso de la revisión que falló nombraba el archivo: al móvil le llega un texto fijo.
        Assert.Equal(PreparacionDto.AvisoRevisionParaElMovil, una.GetProperty("avisoRevision").GetString());
        var texto = una.GetRawText();
        Assert.DoesNotContain("Candidaturas/", texto);
        Assert.DoesNotContain(Cita, texto);
    }

    [Fact]
    public async Task DesdeElPc_LasPreparacionesSeLeenEnteras()
    {
        using var fabrica = new FabricaApi(agentes: true);
        using var http = fabrica.CreateClient();
        var (_, id) = await PreparacionConFallosAsync(fabrica);

        var una = await LeerAsync(await http.GetAsync($"/api/preparaciones/{id}", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal((CvPartida, CvPdf, "Candidaturas/" + Semana, "CV_Persona_Ejemplo_NET_Acme.pdf", Cita, false, true, true, true), Vista(una));
        Assert.Equal(MensajeConRuta, una.GetProperty("avisoRevision").GetString());
    }

    [Theory]
    [InlineData(CanalPeticion.Remoto)]
    [InlineData(CanalPeticion.Local)]
    public async Task UnaPreparacionEnError_AlMovilLeLlegaSinElMensajeQueNombraArchivos(CanalPeticion canal)
    {
        using var fabrica = new FabricaApi(canal: canal, agentes: true);
        using var http = fabrica.CreateClient();
        int id;
        await using (var db = await BdAsync(fabrica))
        {
            var candidatura = Candidatura.Nueva(new Empresa { Nombre = "Fallos Ejemplo", NombreNormalizado = "fallos ejemplo" }, "Backend .NET",
                Ahora, Origen.Manual);
            db.Candidaturas.Add(candidatura);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            var preparacion = Preparacion.Nueva(candidatura.Id, CvPartida, "NET", false, Semana, Ahora);
            preparacion.EmpezarRedaccion(Ahora);
            preparacion.Fallar(Ahora, MensajeConRuta);
            db.Preparaciones.Add(preparacion);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            id = preparacion.Id;
        }

        var una = await LeerAsync(await http.GetAsync($"/api/preparaciones/{id}", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal(("Error", canal == CanalPeticion.Remoto ? PreparacionDto.ErrorParaElMovil : MensajeConRuta, (string?)null),
            (una.GetProperty("estado").GetString(), una.GetProperty("error").GetString(), una.GetProperty("avisoRevision").GetString()));
    }

    [Fact]
    public async Task PorElMovil_CambiarUnaPreparacionYSusOpciones_SiguenDando403_SinTocarNada()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto, agentes: true);
        using var http = fabrica.CreateClient();
        var (candidatura, id) = await PreparacionConFallosAsync(fabrica);

        foreach (var url in new[] { "cancelar", "reintentar", "usar-igualmente", "volver-a-revisar" }.Select(a => $"/api/preparaciones/{id}/{a}"))
        {
            using var respuesta = await http.PostAsync(url, new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
            Assert.Equal((url, DisponibilidadAgentes.MensajeSoloPc), (url, (await LeerAsync(respuesta, HttpStatusCode.Forbidden)).GetProperty("detail").GetString()));
        }
        var opciones = await http.GetAsync($"/api/candidaturas/{candidatura}/preparaciones/opciones", TestContext.Current.CancellationToken);
        Assert.Equal(DisponibilidadAgentes.MensajeSoloPc, (await LeerAsync(opciones, HttpStatusCode.Forbidden)).GetProperty("detail").GetString());

        await using var db = await BdAsync(fabrica);
        var preparacion = await db.Preparaciones.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal((id, EstadoPreparacion.ConFallos), (preparacion.Id, preparacion.Estado));
        Assert.Empty(db.EjecucionesAgente);
    }

    [Fact]
    public async Task PorElMovil_DesdeOtraWeb_LasPreparacionesNoSeLeen()
    {
        using var fabrica = new FabricaApi(canal: CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        var (_, id) = await PreparacionConFallosAsync(fabrica);
        using var peticion = new HttpRequestMessage(HttpMethod.Get, $"/api/preparaciones/{id}");
        peticion.Headers.Add("Sec-Fetch-Site", "cross-site");

        var problema = await LeerAsync(await http.SendAsync(peticion, TestContext.Current.CancellationToken), HttpStatusCode.Forbidden);

        Assert.Equal(DisponibilidadAgentes.MensajeOtroSitio, problema.GetProperty("detail").GetString());
    }
}
