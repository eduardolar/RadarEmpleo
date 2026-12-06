using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="ConstructorArgumentos"/>: la lista exacta de cada tarea (tabla 4.4 del plan de la F7, con lo que fijó el
/// paso 0) y lo que nunca puede aparecer.
/// </summary>
public class ConstructorArgumentosTests
{
    private const string Esquema = """
        {
          "type": "object",
          "properties": { "ok": { "type": "boolean" } }
        }
        """;

    private const string EsquemaMinificado = """{"type":"object","properties":{"ok":{"type":"boolean"}}}""";

    private static readonly string CarpetaDatos = OperatingSystem.IsWindows() ? @"C:\Users\Prueba\AppData\Local\RadarEmpleo" : "/home/prueba/RadarEmpleo";
    private static readonly string ReglaDatos = OperatingSystem.IsWindows() ? "//c/Users/Prueba/AppData/Local/RadarEmpleo" : "//home/prueba/RadarEmpleo";

    private static string Lecturas =>
        $"Read(~/.claude/**),Read({ReglaDatos}/**),Read(./**/appsettings*.json),Read(./Documentos personales/**),Read(./Marca personal/**)";

    private static readonly string[] Comunes =
    [
        "-p", "--output-format", "json", "--json-schema", EsquemaMinificado, "--max-budget-usd", "PRESUPUESTO",
        "--permission-mode", "dontAsk", "--no-session-persistence", "--strict-mcp-config", "--setting-sources", ""
    ];

    private static string[] Con(string presupuesto, params string[] resto) =>
        [.. Comunes.Select(a => a == "PRESUPUESTO" ? presupuesto : a), .. resto];

    private static ValoresArgumentos Valores(string? informe = null) => new(CarpetaDatos, informe);

    private static IReadOnlyList<string> Construir(DefinicionTarea definicion, ValoresArgumentos? valores = null) =>
        ConstructorArgumentos.Construir(definicion, Esquema, valores ?? Valores(informe: "rastreo_2026-11-16.md"));

    [Fact]
    public void AnalizarEncaje_ListaExactaSinNingunaHerramienta()
    {
        // Decisión del 14/11: la app le da la oferta, el perfil y el CV en el prompt; no abre webs ni lee archivos.
        Assert.Equal(Con("0.50", "--tools", ""), Construir(DefinicionesTareas.AnalizarEncaje));
        Assert.Equal(CarpetaTrabajo.Ejecucion, DefinicionesTareas.AnalizarEncaje.Carpeta);
    }

    [Fact]
    public void ExtraerRegistro_ListaExacta()
    {
        // Haiku desde el 24/11: con Sonnet, la salida se comía el presupuesto de la parte.
        Assert.Equal(Con("1.50", "--tools", "", "--model", "claude-haiku-5-5"), Construir(DefinicionesTareas.ExtraerRegistro));
    }

    [Fact]
    public void ConOtroPresupuesto_SoloCambiaElDeMaxBudget()
    {
        // El de cada parte de una tarea por partes.
        Assert.Equal(Con("0.33", "--tools", "", "--model", "claude-haiku-5-5"),
            ConstructorArgumentos.Construir(DefinicionesTareas.ExtraerRegistro, Esquema, Valores(), presupuesto: 0.33m));
    }

    [Fact]
    public void Redactar_ListaExactaSinNingunaHerramienta()
    {
        // Decisiones del 30/11: Claude solo propone textos por tramo; la app escribe el .docx y el PDF.
        Assert.Equal(Con("1.00", "--tools", ""), Construir(DefinicionesTareas.Redactar));
        Assert.Equal(
            new DefinicionTarea(TareaAgente.Redactar, 1.00m, TimeSpan.FromMinutes(8), CarpetaTrabajo.Ejecucion, Herramientas: "", Permitidas: null,
                Denegadas: null, Modelo: null, NombrePrompt: "redactar", SalidaConDatosPersonales: true, Partes: null),
            DefinicionesTareas.Redactar);
        Assert.Same(DefinicionesTareas.Redactar, DefinicionesTareas.De(TareaAgente.Redactar));
        // Las nuevas, al final: el orden de las anteriores no cambia.
        Assert.Equal([TareaAgente.AnalizarEncaje, TareaAgente.ExtraerRegistro, TareaAgente.Rastreo, TareaAgente.Redactar, TareaAgente.Revisar,
                TareaAgente.MejorarPerfil, TareaAgente.ResponderFormulario, TareaAgente.PrepararEntrevista,
                TareaAgente.MejorarLinkedIn, TareaAgente.MensajeReclutador],
            DefinicionesTareas.Todas.Select(d => d.Tarea));
    }

    [Fact]
    public void Revisar_ListaExactaSinNingunaHerramienta()
    {
        // Decisiones del 30/11: el revisor solo lee los tramos que le da la app y responde un veredicto; 0,50 USD y 5 min.
        Assert.Equal(Con("0.50", "--tools", ""), Construir(DefinicionesTareas.Revisar));
        Assert.Equal(
            new DefinicionTarea(TareaAgente.Revisar, 0.50m, TimeSpan.FromMinutes(5), CarpetaTrabajo.Ejecucion, Herramientas: "", Permitidas: null,
                Denegadas: null, Modelo: null, NombrePrompt: "revisar", SalidaConDatosPersonales: true, Partes: null),
            DefinicionesTareas.Revisar);
        Assert.Same(DefinicionesTareas.Revisar, DefinicionesTareas.De(TareaAgente.Revisar));
    }

    [Fact]
    public void MejorarPerfil_ListaExactaSinNingunaHerramienta()
    {
        // Plan de la F14b (30/11): solo propone cambios por número de línea del perfil; 1,00 USD y 10 min.
        Assert.Equal(Con("1.00", "--tools", ""), Construir(DefinicionesTareas.MejorarPerfil));
        Assert.Equal(
            new DefinicionTarea(TareaAgente.MejorarPerfil, 1.00m, TimeSpan.FromMinutes(10), CarpetaTrabajo.Ejecucion, Herramientas: "", Permitidas: null,
                Denegadas: null, Modelo: null, NombrePrompt: "mejorar-perfil", SalidaConDatosPersonales: true, Partes: null),
            DefinicionesTareas.MejorarPerfil);
        Assert.Same(DefinicionesTareas.MejorarPerfil, DefinicionesTareas.De(TareaAgente.MejorarPerfil));
        // Al final del enum (antes de ResponderFormulario): el valor de las demás no cambia.
        Assert.Equal(7, (int)TareaAgente.MejorarPerfil);
    }

    [Fact]
    public void PrepararEntrevista_VaAlFinalDelEnum()
    {
        // F15: al final, para que el valor de las demás no cambie (se guarda como texto, sin migración).
        Assert.Equal(9, (int)TareaAgente.PrepararEntrevista);
        // Detrás, las de la F16: el valor de las demás no cambia.
        Assert.Equal([TareaAgente.PrepararEntrevista, TareaAgente.MejorarLinkedIn, TareaAgente.MensajeReclutador], Enum.GetValues<TareaAgente>()[^3..]);
        Assert.Equal((10, 11), ((int)TareaAgente.MejorarLinkedIn, (int)TareaAgente.MensajeReclutador));
        Assert.Equal(TareaAgente.MensajeReclutador, Enum.GetValues<TareaAgente>()[^1]);
    }

    [Fact]
    public void PrepararEntrevista_ListaExactaSinNingunaHerramientaNiMcp()
    {
        // Plan de la F15 (D6): la ficha, la oferta, el análisis, el perfil, el CV y la carta van como datos; 1,00 USD, 8 min y el
        // modelo por defecto, que se cambia con Agentes:ModeloPrepararEntrevista.
        var argumentos = Construir(DefinicionesTareas.PrepararEntrevista);

        Assert.Equal(Con("1.00", "--tools", ""), argumentos);
        Assert.DoesNotContain("--mcp-config", argumentos);
        Assert.DoesNotContain("--allowedTools", argumentos);
        Assert.DoesNotContain("--disallowedTools", argumentos);
        Assert.Equal(
            new DefinicionTarea(TareaAgente.PrepararEntrevista, 1.00m, TimeSpan.FromMinutes(8), CarpetaTrabajo.Ejecucion, Herramientas: "",
                Permitidas: null, Denegadas: null, Modelo: null, NombrePrompt: "preparar-entrevista", SalidaConDatosPersonales: true, Partes: null),
            DefinicionesTareas.PrepararEntrevista);
        Assert.Same(DefinicionesTareas.PrepararEntrevista, DefinicionesTareas.De(TareaAgente.PrepararEntrevista));
        Assert.Same(DefinicionesTareas.PrepararEntrevista, DefinicionesTareas.PrepararEntrevista.ConModelo("  "));
        Assert.Equal(Con("1.00", "--tools", "", "--model", "sonnet"), Construir(DefinicionesTareas.PrepararEntrevista.ConModelo(" sonnet ")));
    }

    [Fact]
    public void ResponderFormulario_ListaExactaSinNingunaHerramientaNiMcp()
    {
        // Decisiones de Eduardo del 05/12 (F10b): las preguntas van como datos; 0,30 USD, 3 min y «sonnet».
        var argumentos = Construir(DefinicionesTareas.ResponderFormulario);

        Assert.Equal(Con("0.30", "--tools", "", "--model", "sonnet"), argumentos);
        Assert.DoesNotContain("--mcp-config", argumentos);
        Assert.DoesNotContain("--allowedTools", argumentos);
        Assert.Equal(
            new DefinicionTarea(TareaAgente.ResponderFormulario, 0.30m, TimeSpan.FromMinutes(3), CarpetaTrabajo.Ejecucion, Herramientas: "",
                Permitidas: null, Denegadas: null, Modelo: "sonnet", NombrePrompt: "responder-formulario", SalidaConDatosPersonales: true, Partes: null),
            DefinicionesTareas.ResponderFormulario);
        Assert.Same(DefinicionesTareas.ResponderFormulario, DefinicionesTareas.De(TareaAgente.ResponderFormulario));
        Assert.Equal(8, (int)TareaAgente.ResponderFormulario);
        Assert.Equal(Con("0.30", "--tools", "", "--model", "haiku"), Construir(DefinicionesTareas.ResponderFormulario.ConModelo(" haiku ")));
    }

    [Fact]
    public void MejorarLinkedIn_ListaExactaSinNingunaHerramientaNiMcp()
    {
        // Plan de la F16 (06/12): solo propone textos para el perfil de LinkedIn; 0,60 USD, 6 min y el modelo por defecto.
        var argumentos = Construir(DefinicionesTareas.MejorarLinkedIn);

        Assert.Equal(Con("0.60", "--tools", ""), argumentos);
        Assert.DoesNotContain("--mcp-config", argumentos);
        Assert.DoesNotContain("--allowedTools", argumentos);
        Assert.Equal(
            new DefinicionTarea(TareaAgente.MejorarLinkedIn, 0.60m, TimeSpan.FromMinutes(6), CarpetaTrabajo.Ejecucion, Herramientas: "",
                Permitidas: null, Denegadas: null, Modelo: null, NombrePrompt: "mejorar-linkedin", SalidaConDatosPersonales: true, Partes: null),
            DefinicionesTareas.MejorarLinkedIn);
        Assert.Same(DefinicionesTareas.MejorarLinkedIn, DefinicionesTareas.De(TareaAgente.MejorarLinkedIn));
        Assert.Same(DefinicionesTareas.MejorarLinkedIn, DefinicionesTareas.MejorarLinkedIn.ConModelo("  "));
        Assert.Equal(Con("0.60", "--tools", "", "--model", "sonnet"), Construir(DefinicionesTareas.MejorarLinkedIn.ConModelo(" sonnet ")));
    }

    [Fact]
    public void MensajeReclutador_ListaExactaSinNingunaHerramientaNiMcp()
    {
        // Plan de la F16 (06/12): un borrador corto con los datos de la ficha; 0,20 USD, 3 min y «sonnet».
        var argumentos = Construir(DefinicionesTareas.MensajeReclutador);

        Assert.Equal(Con("0.20", "--tools", "", "--model", "sonnet"), argumentos);
        Assert.DoesNotContain("--mcp-config", argumentos);
        Assert.DoesNotContain("--allowedTools", argumentos);
        Assert.Equal(
            new DefinicionTarea(TareaAgente.MensajeReclutador, 0.20m, TimeSpan.FromMinutes(3), CarpetaTrabajo.Ejecucion, Herramientas: "",
                Permitidas: null, Denegadas: null, Modelo: "sonnet", NombrePrompt: "mensaje-reclutador", SalidaConDatosPersonales: true, Partes: null),
            DefinicionesTareas.MensajeReclutador);
        Assert.Same(DefinicionesTareas.MensajeReclutador, DefinicionesTareas.De(TareaAgente.MensajeReclutador));
        Assert.Same(DefinicionesTareas.MensajeReclutador, DefinicionesTareas.MensajeReclutador.ConModelo(null));
        Assert.Equal(Con("0.20", "--tools", "", "--model", "haiku"), Construir(DefinicionesTareas.MensajeReclutador.ConModelo(" haiku ")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void MejorarPerfil_SinModeloEnLaConfiguracion_VaConElDePorDefecto(string? configurado)
    {
        Assert.Same(DefinicionesTareas.MejorarPerfil, DefinicionesTareas.MejorarPerfil.ConModelo(configurado));
        Assert.DoesNotContain("--model", Construir(DefinicionesTareas.MejorarPerfil.ConModelo(configurado)));
    }

    [Fact]
    public void MejorarPerfil_ConModeloEnLaConfiguracion_SoloCambiaElModelo()
    {
        var definicion = DefinicionesTareas.MejorarPerfil.ConModelo(" sonnet ");

        Assert.Equal(DefinicionesTareas.MejorarPerfil with { Modelo = "sonnet" }, definicion);
        Assert.Equal(Con("1.00", "--tools", "", "--model", "sonnet"), Construir(definicion));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Revisar_SinModeloEnLaConfiguracion_VaConElDePorDefecto(string? configurado)
    {
        Assert.Same(DefinicionesTareas.Revisar, DefinicionesTareas.Revisar.ConModelo(configurado));
        Assert.DoesNotContain("--model", Construir(DefinicionesTareas.Revisar.ConModelo(configurado)));
    }

    [Fact]
    public void Revisar_ConModeloEnLaConfiguracion_SoloCambiaElModelo()
    {
        var definicion = DefinicionesTareas.Revisar.ConModelo(" sonnet ");

        Assert.Equal(DefinicionesTareas.Revisar with { Modelo = "sonnet" }, definicion);
        Assert.Equal(Con("0.50", "--tools", "", "--model", "sonnet"), Construir(definicion));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Redactar_SinModeloEnLaConfiguracion_VaConElDePorDefecto(string? configurado)
    {
        Assert.Same(DefinicionesTareas.Redactar, DefinicionesTareas.Redactar.ConModelo(configurado));
        Assert.DoesNotContain("--model", Construir(DefinicionesTareas.Redactar.ConModelo(configurado)));
    }

    [Fact]
    public void Redactar_ConModeloEnLaConfiguracion_SoloCambiaElModelo()
    {
        var definicion = DefinicionesTareas.Redactar.ConModelo(" sonnet ");

        Assert.Equal(DefinicionesTareas.Redactar with { Modelo = "sonnet" }, definicion);
        Assert.Equal(Con("1.00", "--tools", "", "--model", "sonnet"), Construir(definicion));
    }

    [Theory]
    [InlineData("-p")]
    [InlineData("--dangerously-skip-permissions")]
    [InlineData("son net")]
    [InlineData("Sonnet")]
    [InlineData("")]
    public void UnModeloQueNoEsUnNombre_Lanza(string modelo)
    {
        Assert.False(ConstructorArgumentos.EsModeloValido(modelo));
        Assert.Throws<ArgumentException>(() =>
            ConstructorArgumentos.Construir(DefinicionesTareas.ExtraerRegistro with { Modelo = modelo }, Esquema, Valores()));
    }

    [Theory]
    [InlineData("sonnet")]
    [InlineData("claude-haiku-4-5")]
    [InlineData("claude-sonnet-4-5[1m]")]
    public void UnNombreDeModelo_VaEnSuArgumento(string modelo)
    {
        Assert.True(ConstructorArgumentos.EsModeloValido(modelo));
        Assert.Equal(["--model", modelo],
            ConstructorArgumentos.Construir(DefinicionesTareas.ExtraerRegistro with { Modelo = modelo }, Esquema, Valores()).TakeLast(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.5)]
    [InlineData(1.51)]
    public void UnPresupuestoQueNoEsPositivoOPasaDelDeLaTarea_Lanza(double presupuesto)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ConstructorArgumentos.Construir(DefinicionesTareas.ExtraerRegistro, Esquema, Valores(), (decimal)presupuesto));
    }

    // Los únicos sitios que abre el Rastreo (decisión de Eduardo del 29/11): los portales del cazador y Greenhouse, Lever,
    // Ashby y Workable. Escritos aquí otra vez a propósito: cambiar la lista del código tiene que romper este test.
    private const string ReglasWebFetch =
        "WebFetch(domain:tecnoempleo.com),WebFetch(domain:www.tecnoempleo.com),WebFetch(domain:infojobs.net),WebFetch(domain:www.infojobs.net),"
        + "WebFetch(domain:es.indeed.com),WebFetch(domain:es.jooble.org),WebFetch(domain:glassdoor.es),WebFetch(domain:www.glassdoor.es),"
        + "WebFetch(domain:boards.greenhouse.io),WebFetch(domain:job-boards.greenhouse.io),WebFetch(domain:job-boards.eu.greenhouse.io),"
        + "WebFetch(domain:jobs.lever.co),WebFetch(domain:jobs.eu.lever.co),WebFetch(domain:jobs.ashbyhq.com),"
        + "WebFetch(domain:apply.workable.com),WebFetch(domain:jobs.workable.com)";

    [Fact]
    public void Rastreo_ListaExacta()
    {
        Assert.Equal(
            Con("3.00",
                "--tools", "Write,WebFetch,WebSearch",
                "--allowedTools", $"WebSearch,{ReglasWebFetch},Edit(./rastreos/rastreo_2026-11-16_2.md)",
                "--disallowedTools", $"Bash,NotebookEdit,Agent,Skill,Edit(./ofertas-enviadas.md),Edit(./perfil-busqueda.md),{Lecturas},{DominiosRastreo.ReglasWebFetchDenegadas}"),
            Construir(DefinicionesTareas.Rastreo, Valores(informe: "rastreo_2026-11-16_2.md")));
        Assert.Equal(CarpetaTrabajo.Curriculum, DefinicionesTareas.Rastreo.Carpeta);
        Assert.Equal(TimeSpan.FromMinutes(30), DefinicionesTareas.Rastreo.TiempoMaximo);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Rastreo_SinModeloEnLaConfiguracion_VaConElDePorDefecto(string? configurado)
    {
        Assert.Same(DefinicionesTareas.Rastreo, DefinicionesTareas.Rastreo.ConModelo(configurado));
        Assert.DoesNotContain("--model", Construir(DefinicionesTareas.Rastreo.ConModelo(configurado)));
    }

    [Fact]
    public void Rastreo_ConModeloEnLaConfiguracion_SoloCambiaElModelo()
    {
        var definicion = DefinicionesTareas.Rastreo.ConModelo(" sonnet ");

        Assert.Equal(DefinicionesTareas.Rastreo with { Modelo = "sonnet" }, definicion);
        Assert.Equal([.. Construir(DefinicionesTareas.Rastreo), "--model", "sonnet"], Construir(definicion));
    }

    [Fact]
    public void Rastreo_WebFetchSiempreConDominioYSoloLosDeLaLista()
    {
        var argumentos = Construir(DefinicionesTareas.Rastreo);
        var permitidas = Valor(argumentos, "--allowedTools")!.Split(',');
        var deWebFetch = permitidas.Where(p => p.Contains("WebFetch", StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Equal(DominiosRastreo.Todos.Select(d => $"WebFetch(domain:{d})"), deWebFetch);
        Assert.Equal(16, deWebFetch.Count);
        // Nombres de servidor enteros: ni comodines, ni rutas, ni nada que rompa la lista de reglas.
        Assert.All(DominiosRastreo.Todos, d => Assert.Matches(@"\A[a-z0-9-]+(\.[a-z0-9-]+)+\z", d));
        Assert.Equal(DominiosRastreo.Todos.Count, DominiosRastreo.Todos.Distinct().Count());
        Assert.DoesNotContain(DominiosRastreo.Todos, d => d.Contains("linkedin", StringComparison.OrdinalIgnoreCase));
        // WebSearch sí va libre.
        Assert.Contains("WebSearch", permitidas);
    }

    [Fact]
    public void Rastreo_DeniegaCadaWebQueClaudeAbreSinPreguntar()
    {
        // Claude Code abre esas webs con WebFetch aunque no estén permitidas, salvo que una regla deny las cierre.
        var denegadas = Valor(Construir(DefinicionesTareas.Rastreo), "--disallowedTools")!.Split(',');
        var deWebFetch = denegadas.Where(d => d.StartsWith("WebFetch", StringComparison.Ordinal)).ToList();

        Assert.Equal(WebsPreaprobadasClaude.Servidores.Select(s => $"WebFetch(domain:{s})"), deWebFetch);
        Assert.Equal(89, deWebFetch.Count);
        foreach (var web in new[] { "learn.microsoft.com", "cloud.google.com", "www.docker.com", "nodejs.org", "www.mongodb.com",
                     "developer.apple.com", "docs.python.org", "github.com", "huggingface.co", "vercel.com", "www.kaggle.com", "wordpress.org" })
            Assert.Contains($"WebFetch(domain:{web})", deWebFetch);
        // Sin rutas: la regla deny va por servidor.
        Assert.All(deWebFetch, d => Assert.Matches(@"\AWebFetch\(domain:[a-z0-9-]+(\.[a-z0-9-]+)+\)\z", d));
    }

    [Fact]
    public void Rastreo_NoDeniegaNingunPortal()
    {
        var argumentos = Construir(DefinicionesTareas.Rastreo);
        var denegadas = Valor(argumentos, "--disallowedTools")!.Split(',');
        var permitidas = Valor(argumentos, "--allowedTools")!.Split(',');

        Assert.Empty(denegadas.Intersect(permitidas));
        Assert.Empty(WebsPreaprobadasClaude.Servidores.Intersect(DominiosRastreo.Todos, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReglasDenegadas_UnPortalQueTambienEstaPreaprobado_NoSeBloquea()
    {
        Assert.Equal("WebFetch(domain:nodejs.org),WebFetch(domain:go.dev)",
            DominiosRastreo.ReglasDenegadasPara(["nodejs.org", "jobs.lever.co", "ES.INDEED.COM", "go.dev"]));
    }

    [Fact]
    public void Rastreo_ConElEsquemaReal_CabeDeSobraEnLaLineaDeComandosDeWindows()
    {
        // CreateProcess admite 32.767 caracteres; cada argumento puede ir entre comillas y con sus comillas escapadas.
        var argumentos = ConstructorArgumentos.Construir(DefinicionesTareas.Rastreo, Prompts.Esquema(DefinicionesTareas.Rastreo),
            Valores(informe: "rastreo_2026-11-16_12.md"));
        var largo = "claude.exe".Length + argumentos.Sum(a => a.Length + 3 + a.Count(c => c == '"'));

        Assert.InRange(largo, 1, 16_000);
    }

    [Fact]
    public void Rastreo_NoLeeArchivosNiBuscaHerramientas()
    {
        var argumentos = Construir(DefinicionesTareas.Rastreo);
        string[] herramientas = [.. Valor(argumentos, "--tools")!.Split(',')];
        var permitidas = Valor(argumentos, "--allowedTools")!.Split(',');

        Assert.Equal(["Write", "WebFetch", "WebSearch"], herramientas);
        // Cada regla permitida es WebSearch, un WebFetch con dominio o la escritura del informe: nada más.
        Assert.All(permitidas, p => Assert.Matches(
            @"\A(WebSearch|WebFetch\(domain:[a-z0-9.-]+\)|Edit\(\./rastreos/rastreo_2026-11-16\.md\))\z", p));
        var denegadas = Valor(argumentos, "--disallowedTools")!.Split(',');
        foreach (var prohibida in new[] { "Bash", "NotebookEdit", "Agent", "Skill" }) Assert.Contains(prohibida, denegadas);
    }

    [Theory]
    [InlineData("rastreo_2026-11-16.md")]
    [InlineData("rastreo_2026-11-16_2.md")]
    [InlineData("rastreo_2026-11-16_12.md")]
    public void NombreInformeDe_LosArgumentosDeRastreo_EsElQueDioLaApp(string nombre)
    {
        Assert.Equal(nombre, ConstructorArgumentos.NombreInformeDe(Construir(DefinicionesTareas.Rastreo, Valores(informe: nombre))));
    }

    [Fact]
    public void NombreInformeDe_UnaTareaQueNoEscribe_EsNull()
    {
        Assert.Null(ConstructorArgumentos.NombreInformeDe(Construir(DefinicionesTareas.AnalizarEncaje)));
        Assert.Null(ConstructorArgumentos.NombreInformeDe([]));
        Assert.Null(ConstructorArgumentos.NombreInformeDe(["--allowedTools"]));
    }

    [Theory]
    [InlineData("WebSearch")]
    [InlineData("Edit(./rastreos/informe.md)")]
    [InlineData("Edit(./rastreos/../ofertas-enviadas.md)")]
    [InlineData("Edit(./rastreos/rastreo_2026-11-16.md")]
    [InlineData("Edit(./rastreo_2026-11-16.md)")]
    [InlineData("Edit(./rastreos/rastreo_2026-11-16.md),Edit(./rastreos/rastreo_2026-11-17.md)")]
    [InlineData("Edit(./rastreos/rastreo_2026-11-16.md),Write(./otro.md)")]
    [InlineData("Edit(./rastreos/rastreo_2026-11-16.md),Edit")]
    public void NombreInformeDe_SinUnaSolaReglaDeEscrituraConUnNombreDeLaApp_EsNull(string permitidas)
    {
        Assert.Null(ConstructorArgumentos.NombreInformeDe(["-p", "--allowedTools", permitidas]));
    }

    [Fact]
    public void ElEsquemaVaMinificadoEnUnSoloArgumento()
    {
        var argumentos = Construir(DefinicionesTareas.AnalizarEncaje);
        var posicion = argumentos.ToList().IndexOf("--json-schema");
        Assert.Equal(EsquemaMinificado, argumentos[posicion + 1]);
        Assert.DoesNotContain('\n', argumentos[posicion + 1]);
    }

    [Fact]
    public void EsquemaQueNoEsJson_Lanza()
    {
        Assert.Throws<ArgumentException>(() => ConstructorArgumentos.Construir(DefinicionesTareas.AnalizarEncaje, "{no", Valores()));
    }

    // Todas las que tienen definición, también las que se añadan.
    private static readonly TareaAgente[] TodasLasTareas = [.. DefinicionesTareas.Todas.Select(d => d.Tarea)];

    public static TheoryData<TareaAgente> Tareas => new(TodasLasTareas);

    [Theory]
    [MemberData(nameof(Tareas))]
    public void NingunaTareaLeeArchivos(TareaAgente tarea)
    {
        // Desde la F7c tampoco el Rastreo: el perfil y las ya vistas le llegan en el prompt.
        var argumentos = Construir(DefinicionesTareas.De(tarea)!);
        var herramientas = (Valor(argumentos, "--tools") ?? "").Split(',');
        var permitidas = (Valor(argumentos, "--allowedTools") ?? "").Split(',');

        foreach (var lectura in new[] { "Read", "Grep", "Glob" })
        {
            Assert.DoesNotContain(lectura, herramientas);
            Assert.DoesNotContain(permitidas, p => p.StartsWith(lectura, StringComparison.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(Tareas))]
    public void NuncaSaltanLosPermisosNiCarganLaConfiguracionDeUsuario(TareaAgente tarea)
    {
        var argumentos = Construir(DefinicionesTareas.De(tarea)!, Valores("rastreo_2026-11-16.md"));
        var todo = string.Join(" ", argumentos);

        Assert.DoesNotContain("bypassPermissions", todo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dangerously", todo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("--chrome", argumentos);
        Assert.DoesNotContain("--mcp-config", argumentos);
        Assert.DoesNotContain("--agent", argumentos);
        Assert.DoesNotContain("mcp__", todo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("--resume", argumentos);
        Assert.Contains("--strict-mcp-config", argumentos);
        Assert.Contains("--no-session-persistence", argumentos);
        Assert.Equal("dontAsk", Valor(argumentos, "--permission-mode"));
        // Ninguna fuente de configuración: ni las reglas, ni los hooks, ni los agentes y skills de Eduardo.
        Assert.Equal("", Valor(argumentos, "--setting-sources"));
        var herramientas = (Valor(argumentos, "--tools") ?? "").Split(',');
        var permitidas = (Valor(argumentos, "--allowedTools") ?? "").Split(',');
        foreach (var prohibida in new[] { "Bash", "Agent", "Skill", "PowerShell" })
        {
            Assert.DoesNotContain(prohibida, herramientas);
            Assert.DoesNotContain(permitidas, p => p == prohibida || p.StartsWith(prohibida + "(", StringComparison.Ordinal));
        }
        // Read solo con ruta: dentro de la carpeta de trabajo.
        Assert.DoesNotContain("Read", permitidas);
    }

    [Fact]
    public void Rastreo_AunqueNoLea_DeniegaLaConfiguracionDeClaudeLaCarpetaDeDatosYAppsettings()
    {
        // La única tarea que trabaja en Curriculum: por si una versión de Claude le diera una herramienta de lectura.
        var argumentos = Construir(DefinicionesTareas.Rastreo);
        var denegadas = Valor(argumentos, "--disallowedTools")!.Split(',');

        Assert.Contains("Read(~/.claude/**)", denegadas);
        Assert.Contains($"Read({ReglaDatos}/**)", denegadas);
        Assert.Contains("Read(./**/appsettings*.json)", denegadas);
        Assert.Contains("Read(./Documentos personales/**)", denegadas);
        Assert.Contains("Read(./Marca personal/**)", denegadas);
    }

    [Fact]
    public void Rastreo_SoloPermiteEscribirSuInforme()
    {
        var argumentos = Construir(DefinicionesTareas.Rastreo);
        var permitidas = Valor(argumentos, "--allowedTools")!.Split(',');
        var escrituras = permitidas.Where(p => p.StartsWith("Edit", StringComparison.Ordinal) || p.StartsWith("Write", StringComparison.Ordinal)).ToList();

        Assert.Equal(["Edit(./rastreos/rastreo_2026-11-16.md)"], escrituras);
        var denegadas = Valor(argumentos, "--disallowedTools")!.Split(',');
        Assert.Contains("Edit(./ofertas-enviadas.md)", denegadas);
        Assert.Contains("Edit(./perfil-busqueda.md)", denegadas);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("../ofertas-enviadas.md")]
    [InlineData("rastreo_*.md")]
    [InlineData("rastreo_2026-11-16.md),Bash(")]
    [InlineData("rastreo_2026-11-16.md\n")]
    [InlineData("rastreo_2026-11-16_0.md")]
    [InlineData("rastreo_2026-11-16_01.md")]
    [InlineData("rastreo_2026-11-16_007.md")]
    [InlineData("rastreo_2026-11-16_٢.md")]
    [InlineData("rastreo_2026-02-30.md")]
    [InlineData("informe.md")]
    public void Rastreo_ConUnNombreQueNoEsElDeLaApp_Lanza(string? nombre)
    {
        Assert.Throws<ArgumentException>(() => ConstructorArgumentos.Construir(DefinicionesTareas.Rastreo, Esquema, Valores(informe: nombre)));
    }

    [TheorySoloWindows("las carpetas con unidad (C:\\, D:\\) solo son rutas absolutas en Windows")]
    [InlineData(@"C:\Users\x\AppData\Local\RadarEmpleo", "//c/Users/x/AppData/Local/RadarEmpleo")]
    [InlineData(@"D:\datos\", "//d/datos")]
    public void RutaRegla_DaLaFormaQueEntiendeClaude(string carpeta, string regla)
    {
        Assert.Equal(regla, ConstructorArgumentos.RutaRegla(carpeta));
    }

    [TheorySoloWindows("las carpetas con unidad (C:\\) y las UNC solo son rutas absolutas en Windows")]
    [InlineData(@"C:\datos,Bash(x)")]
    [InlineData(@"C:\da(tos)")]
    [InlineData(@"\\servidor\recurso\datos")]
    public void RutaRegla_ConAlgoQueRomperiaLaLista_Lanza(string carpeta)
    {
        Assert.Throws<ArgumentException>(() => ConstructorArgumentos.RutaRegla(carpeta));
    }

    [Fact]
    public void LasTareasQueFaltanNoTienenDefinicion()
    {
        Assert.Null(DefinicionesTareas.De(TareaAgente.RellenarEnvio));
        Assert.Null(DefinicionesTareas.De(TareaAgente.ConfirmarEnvio));
    }

    private static string? Valor(IReadOnlyList<string> argumentos, string opcion)
    {
        var posicion = argumentos.ToList().IndexOf(opcion);
        return posicion < 0 ? null : argumentos[posicion + 1];
    }
}
