using System.Text.Json;
using System.Text.Json.Nodes;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="ManejadorRastreo.Validar"/> (pura): la salida de Claude contra el esquema, oferta a oferta. De principio a
/// fin, por la API y con el ejecutor falso, en <c>Api/RastreoApiTests</c>. Y lo único que escribe
/// <see cref="EjecutorClaudeFalso"/>: el informe de ejemplo, solo bajo la carpeta temporal. Datos inventados.
/// </summary>
public sealed class ManejadorRastreoTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-rastreo-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { if (Directory.Exists(_raiz)) Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal */ }
    }

    private static JsonObject Oferta(string enlace = "https://jobs.lever.co/empresa-ficticia/1") => new()
    {
        ["empresa"] = "Empresa Ficticia S.L.",
        ["puesto"] = "Desarrollador/a .NET Junior",
        ["enlace"] = enlace,
        ["encaje"] = "Alto",
        ["pega"] = "No publican el sueldo."
    };

    private static JsonObject Salida(params JsonNode?[] ofertas) => new()
    {
        ["resumen"] = "Semana normal.",
        ["ofertas"] = new JsonArray(ofertas),
        ["portalesSinRevisar"] = new JsonArray("Portal de ejemplo")
    };

    private static JsonElement Elemento(JsonNode nodo) => JsonSerializer.SerializeToElement(nodo);

    private static void NoVale(JsonNode salida)
    {
        var error = Assert.Throws<ReglaNegocioException>(() => ManejadorRastreo.Validar(Elemento(salida)));
        Assert.Equal(MensajesEjecucion.SalidaNoValida, error.Message);
    }

    [Fact]
    public void Validar_UnaSalidaBuena_LaDevuelveTalCual()
    {
        var sinPega = Oferta("https://ejemplo.com/ofertas/2");
        sinPega.Remove("pega");
        sinPega["encaje"] = "TiroLargo";

        var resultado = ManejadorRastreo.Validar(Elemento(Salida(Oferta(), sinPega)));

        Assert.Equal("Semana normal.", resultado.Resumen);
        Assert.Equal(["Portal de ejemplo"], resultado.PortalesSinRevisar);
        Assert.Equal(
        [
            new OfertaRastreada("Empresa Ficticia S.L.", "Desarrollador/a .NET Junior", "https://jobs.lever.co/empresa-ficticia/1", Encaje.Alto, "No publican el sueldo."),
            // Un enlace https de fuera de los portales no tumba la salida: la oferta se aparta al aplicar.
            new OfertaRastreada("Empresa Ficticia S.L.", "Desarrollador/a .NET Junior", "https://ejemplo.com/ofertas/2", Encaje.TiroLargo, null)
        ], resultado.Ofertas);
    }

    [Fact]
    public void Validar_SinOfertasNiPortales_Vale()
    {
        var resultado = ManejadorRastreo.Validar(Elemento(new JsonObject
        {
            ["resumen"] = "",
            ["ofertas"] = new JsonArray(),
            ["portalesSinRevisar"] = new JsonArray()
        }));

        Assert.Equal("", resultado.Resumen);
        Assert.Empty(resultado.Ofertas);
        Assert.Empty(resultado.PortalesSinRevisar);
    }

    [Fact]
    public void Validar_LosTextos_QuedanEnUnaLineaYSinLoQueNoSeVe()
    {
        var oferta = Oferta();
        oferta["empresa"] = "  Empresa​ Ficticia‮ S.L. ";
        oferta["puesto"] = "Desarrollador/a\n.NET\tJunior";
        oferta["pega"] = "Sin\r\nsueldo⁦.";
        var salida = Salida(oferta);
        salida["resumen"] = "Semana\nnormal‏.";
        salida["portalesSinRevisar"] = new JsonArray("Portal​ de ejemplo", "​", " ");

        var resultado = ManejadorRastreo.Validar(Elemento(salida));

        var limpia = Assert.Single(resultado.Ofertas);
        Assert.Equal("Empresa Ficticia S.L.", limpia.Empresa);
        Assert.Equal("Desarrollador/a .NET Junior", limpia.Puesto);
        Assert.Equal("Sin sueldo.", limpia.Pega);
        Assert.Equal("Semana normal.", resultado.Resumen);
        // Los portales que se quedan en nada no se cuentan.
        Assert.Equal(["Portal de ejemplo"], resultado.PortalesSinRevisar);
    }

    public static TheoryData<string, string?> OfertasQueNoValen => new()
    {
        { "encaje", "alto" },
        { "encaje", " Alto" },
        { "encaje", "No" },
        { "encaje", "SinValorar" },
        { "encaje", "Alto, Medio" },
        { "encaje", "0" },
        { "encaje", null },
        { "enlace", "http://jobs.lever.co/empresa-ficticia/1" },
        { "enlace", "HTTPS://jobs.lever.co/empresa-ficticia/1" },
        { "enlace", "jobs.lever.co/empresa-ficticia/1" },
        { "enlace", "https://" },
        { "enlace", "https:///sin-servidor" },
        { "enlace", "javascript:alert(1)" },
        { "enlace", "https://jobs.lever.co/a b" },
        { "enlace", "https://jobs.lever.co/a\nhttps://otro.example" },
        { "enlace", "https://jobs.lever.co/​oculto" },
        { "enlace", " https://jobs.lever.co/empresa-ficticia/1" },
        { "enlace", "https://jobs.lever.co/" + new string('a', 2000) },
        { "enlace", "" },
        { "enlace", null },
        { "empresa", "" },
        { "empresa", " ​ " },
        { "empresa", null },
        { "empresa", "201 " + new string('e', 197) },
        { "puesto", "" },
        { "puesto", "301 " + new string('p', 297) },
        { "pega", "2001 " + new string('p', 1996) },
    };

    [Theory]
    [MemberData(nameof(OfertasQueNoValen))]
    public void Validar_UnaOfertaQueNoCumple_TumbaLaSalida(string campo, string? valor)
    {
        var mala = Oferta();
        mala[campo] = valor;

        // También detrás de una buena: se miran una a una.
        NoVale(Salida(mala.DeepClone()));
        NoVale(Salida(Oferta(), mala.DeepClone()));
    }

    [Fact]
    public void Validar_LosLimitesJustos_Valen()
    {
        var oferta = Oferta("https://jobs.lever.co/" + new string('a', 2000 - 22));
        oferta["empresa"] = new string('e', 200);
        oferta["puesto"] = new string('p', 300);
        oferta["pega"] = new string('g', 2000);
        var salida = Salida(oferta);
        salida["resumen"] = new string('r', 300);
        salida["portalesSinRevisar"] = new JsonArray(Enumerable.Range(0, 20).Select(_ => (JsonNode)new string('x', 100)).ToArray());

        var resultado = ManejadorRastreo.Validar(Elemento(salida));

        Assert.Equal(2000, Assert.Single(resultado.Ofertas).Enlace.Length);
        Assert.Equal(20, resultado.PortalesSinRevisar.Count);
    }

    [Fact]
    public void Validar_LaEstructuraQueNoEsLaDelEsquema_NoVale()
    {
        Assert.Throws<ReglaNegocioException>(() => ManejadorRastreo.Validar(null));
        NoVale(new JsonArray());
        NoVale(new JsonObject());

        var sinPortales = Salida(Oferta());
        sinPortales.Remove("portalesSinRevisar");
        NoVale(sinPortales);

        var conRuta = Salida(Oferta());
        conRuta["rutaInforme"] = "rastreos/rastreo_2026-11-16.md";
        NoVale(conRuta);

        var otraCaja = Salida(Oferta());
        otraCaja.Remove("ofertas");
        otraCaja["Ofertas"] = new JsonArray();
        NoVale(otraCaja);

        var resumenLargo = Salida(Oferta());
        resumenLargo["resumen"] = new string('r', 301);
        NoVale(resumenLargo);

        var resumenNull = Salida(Oferta());
        resumenNull["resumen"] = null;
        NoVale(resumenNull);

        NoVale(Salida(Oferta(), null));

        var campoDeMas = Oferta();
        campoDeMas["nota"] = "x";
        NoVale(Salida(campoDeMas));

        var encajeNumero = Oferta();
        encajeNumero["encaje"] = 1;
        NoVale(Salida(encajeNumero));

        var portalLargo = Salida(Oferta());
        portalLargo["portalesSinRevisar"] = new JsonArray(new string('x', 101));
        NoVale(portalLargo);

        var portalNull = Salida(Oferta());
        portalNull["portalesSinRevisar"] = new JsonArray((JsonNode?)null);
        NoVale(portalNull);

        var muchosPortales = Salida(Oferta());
        muchosPortales["portalesSinRevisar"] = new JsonArray(Enumerable.Range(0, 21).Select(i => (JsonNode)$"Portal {i}").ToArray());
        NoVale(muchosPortales);

        // Una clave repetida («encaje» dos veces) no se elige: no vale.
        Assert.Throws<ReglaNegocioException>(() => ManejadorRastreo.Validar(JsonDocument.Parse(
            """{"resumen":"","ofertas":[{"empresa":"A","puesto":"B","enlace":"https://jobs.lever.co/a/1","encaje":"Alto","encaje":"Medio"}],"portalesSinRevisar":[]}""").RootElement));
    }

    [Fact]
    public void Validar_MasOfertasDeLasQueAdmiteElContrato_NoVale()
    {
        var maximo = typeof(ResultadoRastreo).GetProperty(nameof(ResultadoRastreo.Ofertas))!
            .GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.MaxLengthAttribute), false)
            .Cast<System.ComponentModel.DataAnnotations.MaxLengthAttribute>().Single().Length;
        JsonNode?[] Ofertas(int n) => Enumerable.Range(0, n).Select(i => (JsonNode?)Oferta($"https://jobs.lever.co/empresa-ficticia/{i}")).ToArray();

        Assert.Equal(maximo, ManejadorRastreo.Validar(Elemento(Salida(Ofertas(maximo)))).Ofertas.Count);
        NoVale(Salida(Ofertas(maximo + 1)));
    }

    // ---------------------------------------------------------------- el informe del ejecutor falso

    private static string InformeDeEjemplo => Path.Combine(FabricaDatos, "agentes", EjecutorClaudeFalso.ArchivoInformeRastreo);

    private static string FabricaDatos => Api.FabricaApi.CarpetaDatosEjemplo;

    private const string Nombre = "rastreo_2026-11-16_2.md";

    private static PeticionClaude Peticion(string carpetaTrabajo, TareaAgente tarea = TareaAgente.Rastreo, string? nombre = Nombre)
    {
        var definicion = DefinicionesTareas.De(tarea)!;
        var argumentos = ConstructorArgumentos.Construir(definicion, Prompts.Esquema(definicion), new ValoresArgumentos(Path.GetTempPath(), nombre));
        return new PeticionClaude(tarea, argumentos, carpetaTrabajo, "prompt", TimeSpan.FromSeconds(30), Path.Combine(carpetaTrabajo, "x.log"));
    }

    [Fact]
    public void CopiarInformeRastreo_ConLaCarpetaBajoLaTemporal_LoDejaConElNombreDeLosArgumentos()
    {
        var temporal = Directory.CreateDirectory(Path.Combine(_raiz, "tmp")).FullName;
        var curriculum = Directory.CreateDirectory(Path.Combine(temporal, "Curriculum")).FullName;

        Assert.True(EjecutorClaudeFalso.CopiarInformeRastreo(Peticion(curriculum), InformeDeEjemplo, temporal));

        var escrito = Assert.Single(Directory.GetFiles(Path.Combine(curriculum, "rastreos")));
        Assert.Equal(Nombre, Path.GetFileName(escrito));
        Assert.Equal(File.ReadAllBytes(InformeDeEjemplo), File.ReadAllBytes(escrito));
    }

    [Fact]
    public void CopiarInformeRastreo_ConLaCarpetaFueraDeLaTemporal_NoEscribeNiCreaNada()
    {
        // «tmp» hace de carpeta temporal del sistema; la Curriculum está al lado, fuera de ella (y otra, con un nombre que
        // empieza igual).
        var temporal = Directory.CreateDirectory(Path.Combine(_raiz, "tmp")).FullName;
        var fuera = Directory.CreateDirectory(Path.Combine(_raiz, "Curriculum")).FullName;
        var parecida = Directory.CreateDirectory(Path.Combine(_raiz, "tmp-otra", "Curriculum")).FullName;

        Assert.False(EjecutorClaudeFalso.CopiarInformeRastreo(Peticion(fuera), InformeDeEjemplo, temporal));
        Assert.False(EjecutorClaudeFalso.CopiarInformeRastreo(Peticion(parecida), InformeDeEjemplo, temporal));
        Assert.False(EjecutorClaudeFalso.CopiarInformeRastreo(Peticion(Path.Combine(temporal, "..", "Curriculum")), InformeDeEjemplo, temporal));

        Assert.Empty(Directory.GetFileSystemEntries(fuera));
        Assert.Empty(Directory.GetFileSystemEntries(parecida));
    }

    [FactConEnlacesSimbolicos]
    public void CopiarInformeRastreo_ConUnEnlaceHaciaFueraEnElCamino_NoEscribe()
    {
        var temporal = Directory.CreateDirectory(Path.Combine(_raiz, "tmp")).FullName;
        var fuera = Directory.CreateDirectory(Path.Combine(_raiz, "Curriculum")).FullName;
        var enlace = Path.Combine(temporal, "Curriculum");
        Directory.CreateSymbolicLink(enlace, fuera);
        try
        {
            Assert.False(EjecutorClaudeFalso.CopiarInformeRastreo(Peticion(enlace), InformeDeEjemplo, temporal));
            Assert.Empty(Directory.GetFileSystemEntries(fuera));
        }
        finally
        {
            Directory.Delete(enlace);
        }
    }

    [Fact]
    public void CopiarInformeRastreo_SinNombreEnLosArgumentosOSiYaEsta_NoEscribeNiPisa()
    {
        var temporal = Directory.CreateDirectory(Path.Combine(_raiz, "tmp")).FullName;
        var curriculum = Directory.CreateDirectory(Path.Combine(temporal, "Curriculum")).FullName;

        // Otra tarea no lleva la regla de escritura del informe.
        Assert.False(EjecutorClaudeFalso.CopiarInformeRastreo(Peticion(curriculum, TareaAgente.AnalizarEncaje, null), InformeDeEjemplo, temporal));
        Assert.False(Directory.Exists(Path.Combine(curriculum, "rastreos")));

        var yaEsta = Path.Combine(Directory.CreateDirectory(Path.Combine(curriculum, "rastreos")).FullName, Nombre);
        File.WriteAllText(yaEsta, "El de antes.");
        Assert.False(EjecutorClaudeFalso.CopiarInformeRastreo(Peticion(curriculum), InformeDeEjemplo, temporal));
        Assert.Equal("El de antes.", File.ReadAllText(yaEsta));
    }

    [Theory]
    [InlineData(ModoFalso.Ok, TareaAgente.Rastreo, true)]
    [InlineData(ModoFalso.Error, TareaAgente.Rastreo, false)]
    [InlineData(ModoFalso.SalidaNoValida, TareaAgente.Rastreo, false)]
    [InlineData(ModoFalso.PresupuestoAgotado, TareaAgente.Rastreo, false)]
    public async Task Ejecutar_SoloElRastreoQueRespondeBien_DejaElInforme(ModoFalso modo, TareaAgente tarea, bool escribe)
    {
        var curriculum = Directory.CreateDirectory(Path.Combine(_raiz, "Curriculum")).FullName;
        var falso = new EjecutorClaudeFalso(new RelojFijo(new DateTime(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc)));
        falso.CargarDe(Path.Combine(FabricaDatos, "agentes"));
        Assert.Equal(InformeDeEjemplo, falso.InformeRastreo);
        falso.Programar(tarea, new RespuestaFalsa(modo));
        var visto = false;
        // El enganche de los tests ya ve el informe: puede cambiarlo o borrarlo como si lo hiciera Claude.
        falso.AntesDeResponder = (p, _) =>
        {
            visto = File.Exists(Path.Combine(p.CarpetaTrabajo, "rastreos", Nombre));
            return Task.CompletedTask;
        };

        await falso.EjecutarAsync(Peticion(curriculum, tarea), (_, _) => { }, CancellationToken.None);

        Assert.Equal(escribe, visto);
        Assert.Equal(escribe, File.Exists(Path.Combine(curriculum, "rastreos", Nombre)));
    }

    [Fact]
    public async Task Ejecutar_SinInformeDeEjemplo_NoEscribeNada()
    {
        var curriculum = Directory.CreateDirectory(Path.Combine(_raiz, "Curriculum")).FullName;
        var falso = new EjecutorClaudeFalso(new RelojFijo(new DateTime(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc)));

        var respuesta = await falso.EjecutarAsync(Peticion(curriculum), (_, _) => { }, CancellationToken.None);

        Assert.True(respuesta.Correcta);
        Assert.Null(falso.InformeRastreo);
        Assert.Empty(Directory.GetFileSystemEntries(curriculum));
    }
}
