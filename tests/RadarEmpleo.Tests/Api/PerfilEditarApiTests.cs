using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Editar <c>perfil-busqueda.md</c> por secciones (F14a): <c>GET /api/perfil</c> con su hash y si se puede editar, y
/// <c>PUT /api/perfil/secciones/{indice}</c> contra la API real, siempre con la carpeta Curriculum y las copias temporales
/// de <see cref="FabricaApi"/> (el perfil inventado de <c>datos-ejemplo</c>).
/// </summary>
public sealed class PerfilEditarApiTests
{
    private const string Url = "/api/perfil/secciones/0";
    private const string Titulo = "Filtros de búsqueda";
    private const string Nuevo = "- Puestos: backend .NET.\n- Zona: Málaga, Cádiz o remoto.";

    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local, string modo = "Local", bool editarPerfil = true) =>
        new(modo: modo, canal: canal,
            configuracion: new Dictionary<string, string?> { ["RadarEmpleo:EditarPerfil"] = editarPerfil ? "true" : "false" });

    private static string RutaPerfil(FabricaApi fabrica) => Path.Combine(fabrica.CarpetaCurriculum, RutasCurriculum.ArchivoPerfil);

    private static string HashDelArchivo(FabricaApi fabrica) => TextoCurriculum.Hash(File.ReadAllBytes(RutaPerfil(fabrica)));

    private static string[] Copias(FabricaApi fabrica) =>
        Directory.Exists(fabrica.CarpetaCopiasPerfil) ? Directory.GetFiles(fabrica.CarpetaCopiasPerfil) : [];

    /// <summary>Lee un archivo que otro tiene abierto para escribir (el bloqueo cogido).</summary>
    private static string LeerCompartido(string ruta)
    {
        using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var lector = new StreamReader(flujo);
        return lector.ReadToEnd();
    }

    private static async Task<JsonElement> Problema(HttpResponseMessage respuesta) =>
        await respuesta.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>El 400 dice el mensaje en <c>detail</c> y en <c>errors</c>, solo con ese campo.</summary>
    private static async Task AssertValidacion(HttpResponseMessage respuesta, string campo, string mensaje)
    {
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await Problema(respuesta);
        Assert.Equal(mensaje, problema.GetProperty("detail").GetString());
        var errores = problema.GetProperty("errors").EnumerateObject().ToList();
        Assert.Equal([campo], errores.Select(e => e.Name));
        Assert.Equal([mensaje], errores[0].Value.EnumerateArray().Select(m => m.GetString()));
    }

    private static async Task AssertProhibido(HttpResponseMessage respuesta, string mensaje)
    {
        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.Equal(mensaje, (await Problema(respuesta)).GetProperty("detail").GetString());
    }

    /// <summary>El 409 con su mensaje y su código fijo (la extensión <c>codigo</c>).</summary>
    private static async Task AssertConflicto(HttpResponseMessage respuesta, string mensaje, string codigo)
    {
        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        var problema = await Problema(respuesta);
        Assert.Equal(mensaje, problema.GetProperty("detail").GetString());
        Assert.Equal(codigo, problema.GetProperty("codigo").GetString());
    }

    // --- GET ---

    [Fact]
    public async Task Obtener_DesdeElPc_DaElHashDelArchivo_EditableYNoDemasiadoLargo()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        var perfil = await http.GetFromJsonAsync<JsonElement>("/api/perfil", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HashDelArchivo(fabrica), perfil.GetProperty("hash").GetString());
        Assert.True(perfil.GetProperty("editable").GetBoolean());
        Assert.False(perfil.GetProperty("demasiadoLargo").GetBoolean());
        Assert.Equal(JsonValueKind.Null, perfil.GetProperty("noGuardable").ValueKind);
        Assert.Equal(JsonValueKind.Null, perfil.GetProperty("motivoNoEditable").ValueKind);
        Assert.Equal(JsonValueKind.Null, perfil.GetProperty("aviso").ValueKind);
    }

    [Theory]
    [InlineData(DisponibilidadAgentes.MensajeSoloElPc, DisponibilidadAgentes.MensajePerfilDesdeElMovil)]
    [InlineData(DisponibilidadAgentes.MensajeDemo, DisponibilidadAgentes.MensajePerfilEnLaDemo)]
    [InlineData(DisponibilidadAgentes.MensajeOtroSitio, DisponibilidadAgentes.MensajePerfilDesdeOtroSitio)]
    [InlineData("Un motivo nuevo que aún no tiene texto del perfil.", "Un motivo nuevo que aún no tiene texto del perfil.")]
    public void MotivoDePerfil_TraduceLosConocidos_YUnoNuevoSaleTalCual(string motivo, string esperado) =>
        Assert.Equal(esperado, DisponibilidadAgentes.MotivoDePerfil(motivo));

    [Theory]
    [InlineData(CanalPeticion.Remoto, "Local", true, "Desde el móvil solo se puede leer. Para cambiarlo, abre la app en el ordenador.")]
    [InlineData(CanalPeticion.Remoto, "Local", false, "Desde el móvil solo se puede leer. Para cambiarlo, abre la app en el ordenador.")]
    [InlineData(CanalPeticion.Local, "Demo", true, "En la demo el perfil solo se puede leer.")]
    [InlineData(CanalPeticion.Local, "Local", false,
        "Editar el perfil desde la app está desactivado en la configuración. Para cambiar el perfil, díselo al equipo /empleo.")]
    public async Task Obtener_DesdeElMovil_EnLaDemoOConEditarApagado_NoEsEditablePeroSeLee_YDicePorQue(CanalPeticion canal, string modo,
        bool editarPerfil, string motivo)
    {
        using var fabrica = Fabrica(canal, modo, editarPerfil);
        using var http = fabrica.CreateClient();

        var perfil = await http.GetFromJsonAsync<JsonElement>("/api/perfil", cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(perfil.GetProperty("editable").GetBoolean());
        Assert.Equal(motivo, perfil.GetProperty("motivoNoEditable").GetString());
        Assert.Equal(HashDelArchivo(fabrica), perfil.GetProperty("hash").GetString());
        Assert.Equal(3, perfil.GetProperty("secciones").GetArrayLength());
    }

    [Fact]
    public async Task Obtener_DesdeOtraWeb_NoEsEditable()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        using var peticion = new HttpRequestMessage(HttpMethod.Get, "/api/perfil");
        peticion.Headers.Add("Sec-Fetch-Site", "cross-site");

        var perfil = await (await http.SendAsync(peticion, TestContext.Current.CancellationToken)).Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(perfil.GetProperty("editable").GetBoolean());
        Assert.Equal("El perfil solo se puede cambiar desde la propia app RadarEmpleo.", perfil.GetProperty("motivoNoEditable").GetString());
    }

    /// <summary>Se cuenta como al guardar: con el BOM, 60.000 caracteres justos ya pasan.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Obtener_DemasiadoLargo_CuentaElBomComoAlGuardar(bool conBom, bool demasiadoLargo)
    {
        using var fabrica = Fabrica();
        const string cabecera = "# Perfil\n\n## Notas\n\n";
        File.WriteAllText(RutaPerfil(fabrica), cabecera + new string('a', EscritorPerfil.MaximoCaracteres - cabecera.Length),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: conBom));
        using var http = fabrica.CreateClient();

        var perfil = await http.GetFromJsonAsync<JsonElement>("/api/perfil", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(demasiadoLargo, perfil.GetProperty("demasiadoLargo").GetBoolean());
        Assert.Equal(demasiadoLargo ? PerfilService.MensajeYaDemasiadoLargo : null, perfil.GetProperty("noGuardable").GetString());
        Assert.Equal(demasiadoLargo ? PerfilService.MensajeYaDemasiadoLargo : null, perfil.GetProperty("motivoNoEditable").GetString());
        Assert.True(perfil.GetProperty("editable").GetBoolean());
    }

    [Fact]
    public async Task Obtener_PerfilEnUtf16_SeLeePeroDiceQueNoSePuedeGuardar_YAlGuardarDa409NoGuardable()
    {
        using var fabrica = Fabrica();
        File.WriteAllText(RutaPerfil(fabrica), "# Perfil\n\n## Filtros de búsqueda\n\n- Málaga\n", Encoding.Unicode);
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        using var http = fabrica.CreateClient();

        var perfil = await http.GetFromJsonAsync<JsonElement>("/api/perfil", cancellationToken: TestContext.Current.CancellationToken);
        var respuesta = await http.PutAsJsonAsync(Url, new { hash = perfil.GetProperty("hash").GetString(), titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        var mensaje = TextoCurriculum.MensajePerfilNoUtf8;
        Assert.Equal("- Málaga", perfil.GetProperty("secciones")[0].GetProperty("markdown").GetString());
        Assert.True(perfil.GetProperty("editable").GetBoolean());
        Assert.False(perfil.GetProperty("demasiadoLargo").GetBoolean());
        Assert.Equal(mensaje, perfil.GetProperty("noGuardable").GetString());
        Assert.Equal(mensaje, perfil.GetProperty("motivoNoEditable").GetString());
        await AssertConflicto(respuesta, mensaje, CodigosPerfil.NoGuardable);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarSeccion_SiElPerfilPasariaDe60000_Da409NoGuardable()
    {
        using var fabrica = Fabrica();
        // La sección cabe (20.000), pero el archivo entero se pasaría.
        File.AppendAllText(RutaPerfil(fabrica), "\n" + new string('a', EscritorPerfil.MaximoCaracteres - 20_000));
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        using var http = fabrica.CreateClient();

        var respuesta = await http.PutAsJsonAsync(Url,
            new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = new string('b', DocumentoPerfil.MaximoCaracteresSeccion) }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertConflicto(respuesta, EscritorPerfil.MensajeDemasiadoLargo, CodigosPerfil.NoGuardable);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    // --- PUT: 200 ---

    [Fact]
    public async Task GuardarSeccion_CambiaSoloEsaSeccion_DevuelveElPerfilNuevoConSuHash_YDejaUnaCopiaDelOriginal()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var original = File.ReadAllText(RutaPerfil(fabrica));
        var hash = HashDelArchivo(fabrica);

        var respuesta = await http.PutAsJsonAsync(Url, new { hash, titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var esperado = DocumentoPerfil.Partir(original).ReemplazarSeccion(0, Titulo, Nuevo).Recomponer();
        Assert.Equal(esperado, File.ReadAllText(RutaPerfil(fabrica)));
        Assert.Equal(original.Replace(
            "- Puestos: desarrollador .NET, Angular o full stack.\n- Zona: Málaga o remoto.\n- Salario mínimo: 22.000 € brutos al año.",
            Nuevo), esperado);

        var perfil = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HashDelArchivo(fabrica), perfil.GetProperty("hash").GetString());
        Assert.NotEqual(hash, perfil.GetProperty("hash").GetString());
        Assert.True(perfil.GetProperty("editable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, perfil.GetProperty("aviso").ValueKind);
        var secciones = perfil.GetProperty("secciones").EnumerateArray().ToList();
        Assert.Equal([Titulo, "Lo que no encaja", "Notas"], secciones.Select(s => s.GetProperty("titulo").GetString()));
        Assert.Equal(Nuevo, secciones[0].GetProperty("markdown").GetString());

        var copia = Assert.Single(Copias(fabrica));
        Assert.Equal(original, File.ReadAllText(copia));
    }

    [Fact]
    public async Task GuardarSeccion_ConLosAgentesApagados_TambienGuarda()
    {
        // FabricaApi arranca con Agentes:Habilitado=false: editar el perfil no depende de Claude.
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        var respuesta = await http.PutAsJsonAsync("/api/perfil/secciones/2",
            new { hash = HashDelArchivo(fabrica), titulo = "Notas", markdown = "" }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var perfil = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("", perfil.GetProperty("secciones")[2].GetProperty("markdown").GetString());
    }

    [Fact]
    public async Task GuardarSeccion_ConElMismoTexto_NoEscribeNiHaceCopia()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        var hash = HashDelArchivo(fabrica);
        var actual = (await http.GetFromJsonAsync<JsonElement>("/api/perfil", cancellationToken: TestContext.Current.CancellationToken)).GetProperty("secciones")[0].GetProperty("markdown").GetString();

        var respuesta = await http.PutAsJsonAsync(Url, new { hash, titulo = Titulo, markdown = actual }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal(hash, (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("hash").GetString());
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarSeccion_ConBomYSaltosDeWindows_LosConserva_YElRestoQuedaIgual()
    {
        using var fabrica = Fabrica();
        var original = "# Perfil\r\n\r\n## Filtros de búsqueda\r\n\r\n- Málaga\r\n\r\n## Notas\r\n\r\n- Señor.\r\n";
        File.WriteAllText(RutaPerfil(fabrica), original, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        using var http = fabrica.CreateClient();

        var respuesta = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = "- Cádiz\n- Remoto" }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal(
            [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(original.Replace("- Málaga", "- Cádiz\r\n- Remoto"))],
            File.ReadAllBytes(RutaPerfil(fabrica)));
    }

    // --- PUT: 400 ---

    [Theory]
    [InlineData("- Uno\n## Otra sección", "La línea 2 («## Otra sección») empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.")]
    [InlineData("# Otro título", "La línea 1 («# Otro título») empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.")]
    [InlineData("Málaga​", "La línea 1 («Málaga») tiene un carácter invisible, de los que se cuelan al copiar de una web o un PDF. Borra esa línea y escríbela a mano.")]
    public async Task GuardarSeccion_MarkdownQueNoVale_Da400ConElCampo_YNoTocaNada(string markdown, string mensaje)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "markdown", mensaje);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarSeccion_DeMasDe20000Caracteres_Da400()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(Url,
            new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = new string('a', DocumentoPerfil.MaximoCaracteresSeccion + 1) }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "markdown", "La sección no puede pasar de 20.000 caracteres.");
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
    }

    [Fact]
    public async Task GuardarSeccion_ConUnTituloQueNoEsElDeEsaSeccion_Da400_YNoTocaNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = "Notas", markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "titulo", PerfilService.MensajeOtraSeccion);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(-1)]
    public async Task GuardarSeccion_ConUnIndiceQueNoExiste_Da400(int indice)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync($"/api/perfil/secciones/{indice}",
            new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "indice", PerfilService.MensajeSinSeccion);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
    }

    [Fact]
    public async Task GuardarSeccion_SinHash_Da400EnEspanol()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        var respuesta = await http.PutAsJsonAsync(Url, new { titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "hash", "Falta el hash del perfil que se ha editado.");
    }

    // --- PUT: 403 ---

    [Fact]
    public async Task GuardarSeccion_DesdeElMovil_Da403AntesDeMirarElCuerpo()
    {
        using var fabrica = Fabrica(CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var valida = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);
        var noValida = await http.PutAsync(Url, new StringContent("no es json", Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken);

        await AssertProhibido(valida, DisponibilidadAgentes.MensajeSoloElPc);
        await AssertProhibido(noValida, DisponibilidadAgentes.MensajeSoloElPc);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarSeccion_EnLaDemo_Da403()
    {
        using var fabrica = Fabrica(modo: "Demo");
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertProhibido(respuesta, DisponibilidadAgentes.MensajeDemo);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
    }

    [Fact]
    public async Task GuardarSeccion_ConEditarPerfilApagado_Da403AntesDeMirarElCuerpo()
    {
        using var fabrica = Fabrica(editarPerfil: false);
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var valida = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);
        var noValida = await http.PutAsJsonAsync(Url, new { titulo = Titulo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertProhibido(valida, DisponibilidadAgentes.MensajeEditarPerfilApagado);
        await AssertProhibido(noValida, DisponibilidadAgentes.MensajeEditarPerfilApagado);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
    }

    [Fact]
    public async Task GuardarSeccion_DesdeOtraWeb_Da403()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        using var peticion = new HttpRequestMessage(HttpMethod.Put, Url)
        {
            Content = JsonContent.Create(new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo })
        };
        peticion.Headers.Add("Sec-Fetch-Site", "cross-site");

        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        await AssertProhibido(respuesta, DisponibilidadAgentes.MensajeOtroSitio);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
    }

    /// <summary>Un navegador antiguo no manda Sec-Fetch-Site: entonces manda Origin, y uno ajeno no pasa.</summary>
    [Fact]
    public async Task GuardarSeccion_ConOriginAjenoYSinSecFetchSite_Da403()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        using var peticion = new HttpRequestMessage(HttpMethod.Put, Url)
        {
            Content = JsonContent.Create(new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo })
        };
        peticion.Headers.Add("Origin", "https://otra-web.example");

        var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

        await AssertProhibido(respuesta, DisponibilidadAgentes.MensajeOtroSitio);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    // --- PUT: 409 ---

    [Fact]
    public async Task GuardarSeccion_ConElPerfilDeSoloLectura_Da409NoGuardable_YNoLoToca()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        File.SetAttributes(RutaPerfil(fabrica), FileAttributes.ReadOnly);
        try
        {
            var respuesta = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

            await AssertConflicto(respuesta, EscritorPerfil.MensajeSoloLectura, CodigosPerfil.NoGuardable);
            Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
            Assert.Empty(Copias(fabrica));
        }
        finally
        {
            File.SetAttributes(RutaPerfil(fabrica), FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task GuardarSeccion_SiElPerfilHaCambiadoDesdeQueSeLeyo_Da409_YNoPisaElCambio()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var hashLeido = HashDelArchivo(fabrica);
        // Lo cambia /empleo (o Eduardo a mano) mientras la pantalla está abierta.
        File.AppendAllText(RutaPerfil(fabrica), "- Añadido a mano.\n");
        var cambiado = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(Url, new { hash = hashLeido, titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertConflicto(respuesta, "El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.", CodigosPerfil.Cambiado);
        Assert.Equal(cambiado, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarSeccion_ConUnaPreparacionDeClaudeEnMarcha_Da409_YNoTocaNada()
    {
        // La API con su BloqueoCompartido de siempre, pero apuntando lo que da por caducado e intenta borrar.
        var caducadosBorrados = new List<string>();
        using var fabrica = new FabricaApi(servicios: s =>
        {
            s.RemoveAll<BloqueoCompartido>();
            s.AddSingleton(sp => new BloqueoCompartido(sp.GetRequiredService<RutasCurriculum>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<BloqueoCompartido>>(), alBorrarCaducado: caducadosBorrados.Add));
        });
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        // El bloqueo que coge una preparación de la F8 (Redactar) de esta misma API mientras trabaja. El 409 sale de la regla
        // (la ejecución 1 lo tiene abierto): el guardado ni intenta borrarlo, que es lo que no depende del sistema (en Windows
        // un archivo abierto no se deja borrar; en Linux, sí). Si la ejecución ya lo hubiera soltado, el guardado lo borraría
        // (EscritorPerfilTests.Guardar_ConElBloqueoQueDejoUnaEjecucionYaTerminada_LoBorraYGuarda).
        var compartido = fabrica.Services.GetRequiredService<BloqueoCompartido>();
        var ahora = DateTime.UtcNow;
        using var preparacion = compartido.Intentar(
            BloqueoEjecucion.DeLaApp(TareaAgente.Redactar, 1, Environment.ProcessId, ahora, TimeSpan.FromMinutes(30)), ahora);
        Assert.True(preparacion.Cogido);
        var bloqueo = LeerCompartido(compartido.Ruta!);

        var respuesta = await http.PutAsJsonAsync(Url, new { hash = HashDelArchivo(fabrica), titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertConflicto(respuesta, EscritorPerfil.MensajeClaudeTrabajando, CodigosPerfil.Ocupado);
        Assert.Empty(caducadosBorrados);
        Assert.Equal(bloqueo, LeerCompartido(compartido.Ruta!));
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarSeccion_SinElPerfil_Da409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var hash = HashDelArchivo(fabrica);
        File.Delete(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(Url, new { hash, titulo = Titulo, markdown = Nuevo }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertConflicto(respuesta,
            "Falta tu perfil de búsqueda (perfil-busqueda.md) en la carpeta Curriculum. Ponlo ahí y vuelve a intentarlo.", CodigosPerfil.NoGuardable);
        Assert.False(File.Exists(RutaPerfil(fabrica)));
    }

    // --- PUT respuestas habituales (F10, PR 3) ---

    private const string UrlRespuestas = "/api/perfil/respuestas-habituales";

    [Fact]
    public async Task GuardarRespuestas_SinLaSeccion_LaCreaAlFinal_SinTocarElRestoDelArchivo()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        var leido = await http.GetFromJsonAsync<JsonElement>("/api/perfil", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(JsonValueKind.Null, leido.GetProperty("respuestasHabituales").GetProperty("indice").ValueKind);

        var respuesta = await http.PutAsJsonAsync(UrlRespuestas, new
        {
            hash = HashDelArchivo(fabrica),
            respuestas = new[] { new { pregunta = "Disponibilidad", respuesta = "Inmediata" } }
        }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var despues = File.ReadAllBytes(RutaPerfil(fabrica));
        // Lo de fuera de la sección queda byte a byte: el archivo nuevo empieza por el de antes y su hash es el mismo.
        Assert.Equal(TextoCurriculum.Hash(antes), TextoCurriculum.Hash(despues[..antes.Length]));
        Assert.Equal("\n## Respuestas habituales de formularios\n\n- **Disponibilidad**: Inmediata\n",
            Encoding.UTF8.GetString(despues[antes.Length..]));
        var perfil = await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        var habituales = perfil.GetProperty("respuestasHabituales");
        Assert.Equal(3, habituales.GetProperty("indice").GetInt32());
        Assert.Equal("Disponibilidad", habituales.GetProperty("respuestas")[0].GetProperty("pregunta").GetString());
        Assert.Equal("Inmediata", habituales.GetProperty("respuestas")[0].GetProperty("respuesta").GetString());
        Assert.Equal(HashDelArchivo(fabrica), perfil.GetProperty("hash").GetString());
        Assert.Single(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarRespuestas_SiElPerfilHaCambiado_Da409_YNoPisaElCambio()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var hashLeido = HashDelArchivo(fabrica);
        File.AppendAllText(RutaPerfil(fabrica), "- Añadido a mano.\n");
        var cambiado = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(UrlRespuestas,
            new { hash = hashLeido, respuestas = new[] { new { pregunta = "Carnet", respuesta = "B" } } }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertConflicto(respuesta, "El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.", CodigosPerfil.Cambiado);
        Assert.Equal(cambiado, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarRespuestas_ConUnaRespuestaDemasiadoLarga_Da400ConElCampo_YNoTocaNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(UrlRespuestas, new
        {
            hash = HashDelArchivo(fabrica),
            respuestas = new[] { new { pregunta = "Carnet", respuesta = "B" }, new { pregunta = "Idiomas", respuesta = new string('a', 1001) } }
        }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "respuestas[1].respuesta", "La respuesta 2 no puede pasar de 1.000 caracteres.");
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarRespuestas_ConMasDe40_Da400()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        var respuesta = await http.PutAsJsonAsync(UrlRespuestas, new
        {
            hash = HashDelArchivo(fabrica),
            respuestas = Enumerable.Range(1, 41).Select(i => new { pregunta = $"P{i}", respuesta = "r" }).ToArray()
        }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "respuestas", RespuestasHabituales.MensajeDemasiadas);
    }

    /// <summary>Respuestas de 1.000 caracteres: 19 caben en los 20.000 de una sección; 21, no.</summary>
    private static object[] RespuestasLargas(int cuantas) =>
        Enumerable.Range(1, cuantas).Select(i => (object)new { pregunta = $"Pregunta {i}", respuesta = new string('r', 1000) }).ToArray();

    [Fact]
    public async Task GuardarRespuestas_AlCrearLaSeccionConMasDe20000Caracteres_Da400_YNoTocaNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(UrlRespuestas, new { hash = HashDelArchivo(fabrica), respuestas = RespuestasLargas(21) }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertValidacion(respuesta, "respuestas", RespuestasHabituales.MensajeDemasiadoTexto);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarRespuestas_CrearCon19000Caracteres_YVolverAGuardar_Funciona()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        var creada = await http.PutAsJsonAsync(UrlRespuestas, new { hash = HashDelArchivo(fabrica), respuestas = RespuestasLargas(19) }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, creada.StatusCode);
        var perfil = await creada.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(19, perfil.GetProperty("respuestasHabituales").GetProperty("respuestas").GetArrayLength());

        var otraVez = await http.PutAsJsonAsync(UrlRespuestas,
            new { hash = perfil.GetProperty("hash").GetString(), respuestas = RespuestasLargas(18) }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, otraVez.StatusCode);
        var guardado = await otraVez.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(18, guardado.GetProperty("respuestasHabituales").GetProperty("respuestas").GetArrayLength());
        Assert.Equal(HashDelArchivo(fabrica), guardado.GetProperty("hash").GetString());
    }

    [Theory]
    [InlineData("Demo", true, DisponibilidadAgentes.MensajeDemo)]
    [InlineData("Local", false, DisponibilidadAgentes.MensajeEditarPerfilApagado)]
    public async Task GuardarRespuestas_EnLaDemoOConEditarPerfilApagado_Da403_YNoTocaNada(string modo, bool editarPerfil, string mensaje)
    {
        using var fabrica = Fabrica(modo: modo, editarPerfil: editarPerfil);
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var respuesta = await http.PutAsJsonAsync(UrlRespuestas,
            new { hash = HashDelArchivo(fabrica), respuestas = new[] { new { pregunta = "Carnet", respuesta = "B" } } }, cancellationToken: TestContext.Current.CancellationToken);

        await AssertProhibido(respuesta, mensaje);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    [Fact]
    public async Task GuardarRespuestas_DesdeElMovil_Da403_YElGetLasEnsenaSinPoderEditar()
    {
        using var fabrica = Fabrica(CanalPeticion.Remoto);
        File.AppendAllText(RutaPerfil(fabrica), "\n## Respuestas habituales de formularios\n\n- **Carnet**: B\n");
        using var http = fabrica.CreateClient();
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));

        var perfil = await http.GetFromJsonAsync<JsonElement>("/api/perfil", cancellationToken: TestContext.Current.CancellationToken);
        var respuesta = await http.PutAsJsonAsync(UrlRespuestas,
            new { hash = HashDelArchivo(fabrica), respuestas = Array.Empty<object>() }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(perfil.GetProperty("editable").GetBoolean());
        Assert.Equal("Carnet", perfil.GetProperty("respuestasHabituales").GetProperty("respuestas")[0].GetProperty("pregunta").GetString());
        await AssertProhibido(respuesta, DisponibilidadAgentes.MensajeSoloElPc);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
    }
}
