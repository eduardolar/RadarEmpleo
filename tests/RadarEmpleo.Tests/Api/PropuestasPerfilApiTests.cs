using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RadarEmpleo.Api.Controllers;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// Las propuestas de «Mejorar el perfil» (F14b) por la API real: <c>GET /api/perfil/propuestas[/{id}]</c> y
/// <c>POST /api/perfil/propuestas/{id}/aplicar</c>, con la Curriculum y las copias temporales de <see cref="FabricaApi"/> (el
/// perfil inventado de <c>datos-ejemplo</c>) y las ejecuciones sembradas en la BD temporal. Nunca se lanza Claude.
/// </summary>
public sealed class PropuestasPerfilApiTests
{
    private static readonly DateTime Ahora = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>El perfil de ejemplo, línea a línea (la 19 es la vacía tras el último salto).</summary>
    private static readonly string[] LineasOriginales =
    [
        "# Perfil de búsqueda (ejemplo inventado)", "", "Todo lo que hay aquí es inventado. Sirve para los tests de RadarEmpleo.", "",
        "## Filtros de búsqueda", "", "- Puestos: desarrollador .NET, Angular o full stack.", "- Zona: Málaga o remoto.",
        "- Salario mínimo: 22.000 € brutos al año.", "", "## Lo que no encaja", "", "- Inglés C1 obligatorio.",
        "- Más de 5 años de experiencia.", "", "## Notas", "", "- Los CV de cada semana van en `Candidaturas\\Semana …\\`.", ""
    ];

    private static string Original => string.Join("\n", LineasOriginales);

    /// <summary>Lo que dice Claude: cuatro que valen (ids 1 a 4, en el orden del perfil) y una que toca el título.</summary>
    private static JsonElement SalidaClaude => JsonSerializer.SerializeToElement(new
    {
        propuestas = new object[]
        {
            new { tipo = "Anadir", linea = 16, despues = "- Revisar cada lunes.", porque = "Se olvidan." },
            new { tipo = "Cambiar", linea = 8, despues = "- Zona: Málaga, o remoto en España.", porque = "Cuatro descartes por zona." },
            new { tipo = "Quitar", linea = 9, despues = "", porque = "Nadie publica el salario." },
            new { tipo = "Anadir", linea = 14, despues = "- Solo presencial fuera de Málaga.", porque = "Dos descartes." },
            new { tipo = "Cambiar", linea = 1, despues = "# Otro título", porque = "Más claro." }
        }
    });

    /// <param name="alGuardar">Si no es null, el escritor de verdad con esto antes y después (otro programa que se cruza).</param>
    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local, bool editarPerfil = true, bool agentes = false,
        (Action<IServiceProvider> Antes, Action<IServiceProvider> Despues)? alGuardar = null) =>
        new(canal: canal, agentes: agentes,
            configuracion: new Dictionary<string, string?> { ["RadarEmpleo:EditarPerfil"] = editarPerfil ? "true" : "false" },
            servicios: s =>
            {
                s.RemoveAll<IClock>();
                s.AddSingleton<IClock>(new RelojFijo(Ahora));
                if (alGuardar is not (var antes, var despues)) return;
                s.RemoveAll<IEscritorPerfil>();
                s.AddSingleton<IEscritorPerfil>(sp => new EscritorCruzado(ActivatorUtilities.CreateInstance<EscritorPerfil>(sp),
                    () => antes(sp), () => despues(sp)));
            });

    private sealed class EscritorCruzado(IEscritorPerfil real, Action antes, Action despues) : IEscritorPerfil
    {
        public async Task<PerfilGuardado> GuardarAsync(string hashLeido, Func<string, string> transformar)
        {
            antes();
            var guardado = await real.GuardarAsync(hashLeido, transformar);
            despues();
            return guardado;
        }

        public int LimpiarTemporalesHuerfanos() => real.LimpiarTemporalesHuerfanos();
    }

    private static readonly Action<IServiceProvider> Nada = _ => { };

    private static string RutaPerfil(IServiceProvider sp) => sp.GetRequiredService<RutasCurriculum>().Perfil!;

    private static string RutaPerfil(FabricaApi fabrica) => Path.Combine(fabrica.CarpetaCurriculum, RutasCurriculum.ArchivoPerfil);

    private static string HashDelArchivo(FabricaApi fabrica) => TextoCurriculum.Hash(File.ReadAllBytes(RutaPerfil(fabrica)));

    private static string[] Copias(FabricaApi fabrica) =>
        Directory.Exists(fabrica.CarpetaCopiasPerfil) ? Directory.GetFiles(fabrica.CarpetaCopiasPerfil) : [];

    /// <summary>Las propuestas tal como las guardaría el manejador con el perfil que hay ahora en la carpeta.</summary>
    private static PropuestasPerfilGuardadas Propuestas(FabricaApi fabrica, JsonElement? salida = null)
    {
        var validadas = SalidaMejorarPerfil.Validar(salida ?? SalidaClaude, DocumentoPerfil.Partir(File.ReadAllText(RutaPerfil(fabrica))));
        return new PropuestasPerfilGuardadas(HashDelArchivo(fabrica), validadas.Propuestas, validadas.Descartadas);
    }

    /// <summary>Una MejorarPerfil terminada (bien con esas propuestas, o en Error) directamente en la BD.</summary>
    private static async Task<int> SembrarAsync(FabricaApi fabrica, PropuestasPerfilGuardadas? guardadas,
        TareaAgente tarea = TareaAgente.MejorarPerfil)
    {
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var ejecucion = EjecucionAgente.Nueva(tarea, "{}", 1.00m, 600, null, Ahora.AddMinutes(-5));
        ejecucion.Empezar(Ahora.AddMinutes(-4), null, null);
        if (guardadas is null) ejecucion.Fallar(Ahora.AddMinutes(-2), "Claude ha fallado.");
        else ejecucion.Terminar(Ahora.AddMinutes(-2), 0.20m, 1, null, "Claude propone 4 cambios en el perfil.",
            ManejadorMejorarPerfil.Guardar(guardadas), null, null);
        db.EjecucionesAgente.Add(ejecucion);
        await db.SaveChangesAsync();
        return ejecucion.Id;
    }

    private static Task<HttpResponseMessage> AplicarAsync(HttpClient http, int id, string hash, params int[] ids) =>
        http.PostAsJsonAsync($"/api/perfil/propuestas/{id}/aplicar", new { hash, ids });

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage respuesta, HttpStatusCode codigo)
    {
        Assert.Equal(codigo, respuesta.StatusCode);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task AssertProblema(HttpResponseMessage respuesta, HttpStatusCode codigo, string mensaje, string? codigoFijo = null)
    {
        var problema = await LeerAsync(respuesta, codigo);
        Assert.Equal(mensaje, problema.GetProperty("detail").GetString());
        Assert.Equal(codigoFijo, problema.TryGetProperty("codigo", out var c) ? c.GetString() : null);
    }

    /// <summary>Sin ninguna mejora terminada bien, la última da 204 sin cuerpo (ni tipo de contenido).</summary>
    private static async Task AssertSinPropuestas(HttpClient http)
    {
        using var respuesta = await http.GetAsync("/api/perfil/propuestas");
        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        Assert.Equal("", await respuesta.Content.ReadAsStringAsync());
        Assert.Null(respuesta.Content.Headers.ContentType);
    }

    /// <param name="enConflicto">Los ids de <c>propuestasEnConflicto</c>, o null si el 400 no la trae.</param>
    private static async Task AssertValidacion(HttpResponseMessage respuesta, string mensaje, int[]? enConflicto = null)
    {
        var problema = await LeerAsync(respuesta, HttpStatusCode.BadRequest);
        Assert.Equal(mensaje, problema.GetProperty("detail").GetString());
        var error = Assert.Single(problema.GetProperty("errors").EnumerateObject());
        Assert.Equal("ids", error.Name);
        Assert.Equal([mensaje], error.Value.EnumerateArray().Select(m => m.GetString()));
        if (enConflicto is null) Assert.False(problema.TryGetProperty("propuestasEnConflicto", out _));
        else Assert.Equal(enConflicto, problema.GetProperty("propuestasEnConflicto").EnumerateArray().Select(i => i.GetInt32()));
    }

    private static List<int> Ids(JsonElement propuestas) => propuestas.GetProperty("aplicadas").EnumerateArray().Select(i => i.GetInt32()).ToList();

    // --- GET ---

    [Fact]
    public async Task Obtener_DaLasPropuestasConSuAntes_LasDescartadas_YQueSePuedenAplicar_PorIdYLaUltima()
    {
        using var fabrica = Fabrica();
        Assert.Equal(Original, File.ReadAllText(RutaPerfil(fabrica)));
        var guardadas = Propuestas(fabrica);
        await SembrarAsync(fabrica, null);
        var id = await SembrarAsync(fabrica, guardadas);
        await SembrarAsync(fabrica, guardadas, TareaAgente.Rastreo);
        using var http = fabrica.CreateClient();

        var porId = await http.GetFromJsonAsync<PropuestasPerfilDto>($"/api/perfil/propuestas/{id}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken);
        var ultima = await http.GetFromJsonAsync<PropuestasPerfilDto>("/api/perfil/propuestas", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken);

        foreach (var dto in new[] { porId!, ultima! })
        {
            Assert.Equal(id, dto.EjecucionId);
            Assert.Equal(Ahora.AddMinutes(-2), dto.Fecha);
            Assert.Equal(HashDelArchivo(fabrica), dto.HashPerfil);
            Assert.Equal(
            [
                new PropuestaPerfil(1, TipoPropuestaPerfil.Cambiar, 8, "Filtros de búsqueda", "- Zona: Málaga o remoto.",
                    "- Zona: Málaga, o remoto en España.", "Cuatro descartes por zona."),
                new PropuestaPerfil(2, TipoPropuestaPerfil.Quitar, 9, "Filtros de búsqueda", "- Salario mínimo: 22.000 € brutos al año.",
                    "", "Nadie publica el salario."),
                new PropuestaPerfil(3, TipoPropuestaPerfil.Anadir, 14, "Lo que no encaja", "- Más de 5 años de experiencia.",
                    "- Solo presencial fuera de Málaga.", "Dos descartes."),
                new PropuestaPerfil(4, TipoPropuestaPerfil.Anadir, 16, "Notas", "## Notas", "- Revisar cada lunes.", "Se olvidan.")
            ], dto.Propuestas);
            Assert.Equal([new PropuestaPerfilDescartada(1, SalidaMejorarPerfil.MotivoFueraDeSecciones)], dto.Descartadas);
            Assert.Empty(dto.Aplicadas);
            Assert.Null(dto.FechaAplicadas);
            Assert.False(dto.PerfilCambiado);
            Assert.True(dto.Aplicables);
            Assert.Null(dto.MotivoNoAplicables);
        }
    }

    [Theory]
    [InlineData(CanalPeticion.Local, true, PropuestasPerfilService.MensajePerfilCambiado)]
    [InlineData(CanalPeticion.Remoto, false, DisponibilidadAgentes.MensajePerfilDesdeElMovil)]
    public async Task Obtener_ConElPerfilCambiadoODesdeElMovil_SeLeenPeroNoSonAplicables_YDicePorQue(CanalPeticion canal, bool cambiar,
        string motivo)
    {
        using var fabrica = Fabrica(canal);
        var id = await SembrarAsync(fabrica, Propuestas(fabrica));
        if (cambiar) File.AppendAllText(RutaPerfil(fabrica), "- Añadido a mano.\n");
        using var http = fabrica.CreateClient();

        var dto = (await http.GetFromJsonAsync<PropuestasPerfilDto>($"/api/perfil/propuestas/{id}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;

        Assert.Equal(cambiar, dto.PerfilCambiado);
        Assert.False(dto.Aplicables);
        Assert.Equal(motivo, dto.MotivoNoAplicables);
        Assert.Equal(4, dto.Propuestas.Count);
    }

    [Fact]
    public async Task VerOAplicar_SinNinguna_Da204_YQueNoExiste_DeOtraTarea_OQueTerminoMal_Da404O409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await AssertSinPropuestas(http);

        var fallida = await SembrarAsync(fabrica, null);
        var rastreo = await SembrarAsync(fabrica, Propuestas(fabrica), TareaAgente.Rastreo);

        await AssertSinPropuestas(http);
        await AssertProblema(await http.GetAsync("/api/perfil/propuestas/999", TestContext.Current.CancellationToken), HttpStatusCode.NotFound, PerfilController.MensajeMejoraNoEncontrada);
        await AssertProblema(await http.GetAsync($"/api/perfil/propuestas/{rastreo}", TestContext.Current.CancellationToken), HttpStatusCode.NotFound,
            PerfilController.MensajeMejoraNoEncontrada);
        await AssertProblema(await http.GetAsync($"/api/perfil/propuestas/{fallida}", TestContext.Current.CancellationToken), HttpStatusCode.Conflict,
            PropuestasPerfilService.MensajeTerminoMal, CodigosPropuestasPerfil.SinPropuestas);
        await AssertProblema(await AplicarAsync(http, 999, HashDelArchivo(fabrica), 1), HttpStatusCode.NotFound,
            PerfilController.MensajeMejoraNoEncontrada);
        await AssertProblema(await AplicarAsync(http, fallida, HashDelArchivo(fabrica), 1), HttpStatusCode.Conflict,
            PropuestasPerfilService.MensajeTerminoMal, CodigosPropuestasPerfil.SinPropuestas);
    }

    // --- POST aplicar: 200 ---

    [Fact]
    public async Task Aplicar_Todas_EscribeElArchivoExacto_DejaCopia_YQuedanApuntadas()
    {
        using var fabrica = Fabrica();
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        using var http = fabrica.CreateClient();

        var perfil = await LeerAsync(await AplicarAsync(http, id, guardadas.HashPerfil, 4, 2, 1, 3), HttpStatusCode.OK);

        Assert.Equal(string.Join("\n",
            "# Perfil de búsqueda (ejemplo inventado)", "", "Todo lo que hay aquí es inventado. Sirve para los tests de RadarEmpleo.", "",
            "## Filtros de búsqueda", "", "- Puestos: desarrollador .NET, Angular o full stack.", "- Zona: Málaga, o remoto en España.", "",
            "## Lo que no encaja", "", "- Inglés C1 obligatorio.", "- Más de 5 años de experiencia.", "- Solo presencial fuera de Málaga.", "",
            "## Notas", "- Revisar cada lunes.", "", "- Los CV de cada semana van en `Candidaturas\\Semana …\\`.", ""),
            File.ReadAllText(RutaPerfil(fabrica)));
        Assert.Equal(HashDelArchivo(fabrica), perfil.GetProperty("hash").GetString());
        Assert.Equal(JsonValueKind.Null, perfil.GetProperty("aviso").ValueKind);
        Assert.Equal(Original, File.ReadAllText(Assert.Single(Copias(fabrica))));

        var dto = (await http.GetFromJsonAsync<PropuestasPerfilDto>($"/api/perfil/propuestas/{id}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal([1, 2, 3, 4], dto.Aplicadas);
        Assert.Equal(Ahora, dto.FechaAplicadas);
        Assert.False(dto.Aplicables);
        Assert.True(dto.PerfilCambiado);
        Assert.Equal(PropuestasPerfilService.MensajeYaAplicadas, dto.MotivoNoAplicables);
    }

    [Fact]
    public async Task Aplicar_UnaParte_SoloCambiaEsas()
    {
        using var fabrica = Fabrica();
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        using var http = fabrica.CreateClient();

        var perfil = await LeerAsync(await AplicarAsync(http, id, guardadas.HashPerfil, 3), HttpStatusCode.OK);

        Assert.Equal(Original.Replace("- Más de 5 años de experiencia.\n", "- Más de 5 años de experiencia.\n- Solo presencial fuera de Málaga.\n"),
            File.ReadAllText(RutaPerfil(fabrica)));
        Assert.Equal("- Inglés C1 obligatorio.\n- Más de 5 años de experiencia.\n- Solo presencial fuera de Málaga.",
            perfil.GetProperty("secciones")[1].GetProperty("markdown").GetString());
        Assert.Equal([3], Ids((await http.GetFromJsonAsync<JsonElement>($"/api/perfil/propuestas/{id}", cancellationToken: TestContext.Current.CancellationToken))));
    }

    [Fact]
    public async Task Aplicar_Ninguna_NoTocaNada_NiLasApunta()
    {
        using var fabrica = Fabrica();
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        using var http = fabrica.CreateClient();

        var perfil = await LeerAsync(await AplicarAsync(http, id, guardadas.HashPerfil), HttpStatusCode.OK);

        var url = $"/api/perfil/propuestas/{id}/aplicar";
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.PostAsync(url, new StringContent("{}", Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken)).StatusCode);

        Assert.Equal(guardadas.HashPerfil, perfil.GetProperty("hash").GetString());
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
        var dto = (await http.GetFromJsonAsync<PropuestasPerfilDto>($"/api/perfil/propuestas/{id}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Empty(dto.Aplicadas);
        Assert.True(dto.Aplicables);
    }

    // --- POST aplicar: 400 ---

    [Theory]
    [InlineData(new[] { 1, 9 })]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 2, 1, 2 })]
    public async Task Aplicar_IdsQueNoSonDeEstaMejoraORepetidos_Da400_YNoTocaNada(int[] ids)
    {
        using var fabrica = Fabrica();
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        using var http = fabrica.CreateClient();

        await AssertValidacion(await AplicarAsync(http, id, guardadas.HashPerfil, ids),
            "Algo no ha ido bien con lo marcado. Recarga la página y vuelve a marcarlas.");

        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
        Assert.Empty(Ids(await http.GetFromJsonAsync<JsonElement>($"/api/perfil/propuestas/{id}", cancellationToken: TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Aplicar_UnaCombinacionQueRompeUnaSeccion_Da400ConLaSeccionYLaLineaYLasPropuestasEnConflicto_YNoEscribe()
    {
        using var fabrica = Fabrica();
        File.WriteAllText(RutaPerfil(fabrica), "# Perfil\n\n## Notas\n\nTexto\n\n- b\n");
        var guardadas = Propuestas(fabrica, JsonSerializer.SerializeToElement(new
        {
            propuestas = new object[]
            {
                new { tipo = "Quitar", linea = 6, despues = "", porque = "Sobra." },
                new { tipo = "Cambiar", linea = 7, despues = "---", porque = "Separa." }
            }
        }));
        Assert.Equal(2, guardadas.Propuestas.Count);
        var id = await SembrarAsync(fabrica, guardadas);
        var antes = File.ReadAllBytes(RutaPerfil(fabrica));
        using var http = fabrica.CreateClient();

        await AssertValidacion(await AplicarAsync(http, id, guardadas.HashPerfil, 1, 2),
            "Esas propuestas juntas no se pueden guardar: en la sección «Notas», la línea 2 («---») es una raya justo debajo"
            + " de un texto, y eso convierte ese texto en un título. Deja una línea en blanco antes de la raya.", enConflicto: [1, 2]);

        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
        Assert.Empty(Ids(await http.GetFromJsonAsync<JsonElement>($"/api/perfil/propuestas/{id}", cancellationToken: TestContext.Current.CancellationToken)));
    }

    // --- POST aplicar: 403 ---

    [Theory]
    [InlineData(CanalPeticion.Remoto, true, DisponibilidadAgentes.MensajeSoloElPc)]
    [InlineData(CanalPeticion.Local, false, DisponibilidadAgentes.MensajeEditarPerfilApagado)]
    public async Task Aplicar_DesdeElMovilOConEditarApagado_Da403AntesDeMirarElCuerpo(CanalPeticion canal, bool editar, string mensaje)
    {
        using var fabrica = Fabrica(canal, editar);
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        using var http = fabrica.CreateClient();

        await AssertProblema(await AplicarAsync(http, id, guardadas.HashPerfil, 1), HttpStatusCode.Forbidden, mensaje);
        await AssertProblema(await http.PostAsync($"/api/perfil/propuestas/{id}/aplicar", new StringContent("x", Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken),
            HttpStatusCode.Forbidden, mensaje);

        Assert.Equal(Original, File.ReadAllText(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }

    // --- POST aplicar: 409 ---

    [Fact]
    public async Task Aplicar_ConElPerfilCambiado_Da409PerfilCambiado_YNoPisaElCambio()
    {
        using var fabrica = Fabrica();
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        File.AppendAllText(RutaPerfil(fabrica), "- Añadido a mano.\n");
        var cambiado = File.ReadAllBytes(RutaPerfil(fabrica));
        using var http = fabrica.CreateClient();

        await AssertProblema(await AplicarAsync(http, id, guardadas.HashPerfil, 1), HttpStatusCode.Conflict,
            PropuestasPerfilService.MensajePerfilCambiado, CodigosPerfil.Cambiado);
        // Y con el hash que hay ahora tampoco: las propuestas son del otro.
        await AssertProblema(await AplicarAsync(http, id, HashDelArchivo(fabrica), 1), HttpStatusCode.Conflict,
            PropuestasPerfilService.MensajePerfilCambiado, CodigosPerfil.Cambiado);

        Assert.Equal(cambiado, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
        Assert.Empty(Ids(await http.GetFromJsonAsync<JsonElement>($"/api/perfil/propuestas/{id}", cancellationToken: TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Aplicar_DosVeces_LaSegundaDa409YaAplicadas_YNoTocaNada()
    {
        using var fabrica = Fabrica();
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        using var http = fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await AplicarAsync(http, id, guardadas.HashPerfil, 1)).StatusCode);
        var despues = File.ReadAllBytes(RutaPerfil(fabrica));

        await AssertProblema(await AplicarAsync(http, id, guardadas.HashPerfil, 3), HttpStatusCode.Conflict,
            PropuestasPerfilService.MensajeYaAplicadas, CodigosPropuestasPerfil.YaAplicadas);

        Assert.Equal(despues, File.ReadAllBytes(RutaPerfil(fabrica)));
        Assert.Single(Copias(fabrica));
        Assert.Equal([1], Ids(await http.GetFromJsonAsync<JsonElement>($"/api/perfil/propuestas/{id}", cancellationToken: TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Aplicar_GuardadoPeroSinPoderReleerlo_Da409GuardadoSinComprobar_YQuedanApuntadas()
    {
        using var fabrica = Fabrica(alGuardar: (Nada, sp => File.Delete(RutaPerfil(sp))));
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        using var http = fabrica.CreateClient();

        var respuesta = await AplicarAsync(http, id, guardadas.HashPerfil, 1);

        await AssertProblema(respuesta, HttpStatusCode.Conflict,
            EscritorPerfil.MensajeGuardadoSinPoderLeerlo(Path.GetFileName(Assert.Single(Copias(fabrica)))), CodigosPerfil.GuardadoSinComprobar);
        Assert.Equal([1], Ids(await http.GetFromJsonAsync<JsonElement>($"/api/perfil/propuestas/{id}", cancellationToken: TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Aplicar_SiNoSePuedenApuntarDespuesDeGuardar_Da200ConElPerfilGuardado()
    {
        // La ejecución desaparece justo después de guardar: apuntarlas falla, pero el perfil ya está escrito.
        using var fabrica = Fabrica(alGuardar: (Nada, sp =>
        {
            using var db = sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();
            db.EjecucionesAgente.ExecuteDelete();
        }));
        var guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        using var http = fabrica.CreateClient();

        var perfil = await LeerAsync(await AplicarAsync(http, id, guardadas.HashPerfil, 2), HttpStatusCode.OK);

        Assert.Equal(Original.Replace("- Salario mínimo: 22.000 € brutos al año.\n", ""), File.ReadAllText(RutaPerfil(fabrica)));
        Assert.Equal(HashDelArchivo(fabrica), perfil.GetProperty("hash").GetString());
    }

    [Fact]
    public async Task Aplicar_DosALaVez_LaQueLlegaTardeDa409YaAplicadas()
    {
        // Mientras esta espera turno, otra petición guarda la propuesta 3 y la apunta.
        PropuestasPerfilGuardadas? guardadas = null;
        using var fabrica = Fabrica(alGuardar: (sp =>
        {
            File.AppendAllText(RutaPerfil(sp), "- Lo de la otra petición.\n");
            using var db = sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();
            db.EjecucionesAgente.Single().CambiarResultado(ManejadorMejorarPerfil.Guardar(guardadas! with { Aplicadas = [3] }));
            db.SaveChanges();
        }, Nada));
        guardadas = Propuestas(fabrica);
        var id = await SembrarAsync(fabrica, guardadas);
        using var http = fabrica.CreateClient();

        await AssertProblema(await AplicarAsync(http, id, guardadas.HashPerfil, 1), HttpStatusCode.Conflict,
            PropuestasPerfilService.MensajeYaAplicadas, CodigosPropuestasPerfil.YaAplicadas);

        Assert.Equal(Original + "- Lo de la otra petición.\n", File.ReadAllText(RutaPerfil(fabrica)));
        Assert.Empty(Copias(fabrica));
    }
}
