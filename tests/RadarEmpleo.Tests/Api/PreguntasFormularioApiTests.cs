using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <c>POST /api/envios/{id}/preguntas</c>, <c>GET /api/envios/{id}/preguntas/{ejecucionId}</c> y
/// <c>GET /api/envios/{id}/preguntas/ultima</c> (F10b) con el ejecutor falso: nunca se lanza Claude. Datos inventados.
/// </summary>
public class PreguntasFormularioApiTests
{
    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local) => new(canal: canal, agentes: true);

    private static EjecutorClaudeFalso Falso(FabricaApi fabrica) => (EjecutorClaudeFalso)fabrica.Services.GetRequiredService<IEjecutorClaude>();

    /// <summary>Una solicitud por LinkedIn pendiente, sin documentos en el disco (el prompt va sin CV).</summary>
    private static async Task<int> SolicitudAsync(FabricaApi fabrica)
    {
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var ahora = DateTime.UtcNow;
        var empresa = await db.Empresas.FirstOrDefaultAsync() ?? new Empresa { Nombre = "Empresa Ficticia", NombreNormalizado = "empresa ficticia" };
        var candidatura = Candidatura.Nueva(empresa, "Backend .NET", ahora, Origen.Manual);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        var preparacion = Preparacion.Nueva(candidatura.Id, "CV.docx", "NET", false, "Semana", ahora);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();
        var envio = Envio.NuevoPorPortal(candidatura.Id, preparacion.Id, CanalEnvio.LinkedIn, "https://www.linkedin.com/jobs/view/4000000001",
            [new AdjuntoEnvio(999, "CV.pdf", 10, new string('a', 64))], ahora);
        db.Envios.Add(envio);
        await db.SaveChangesAsync();
        return envio.Id;
    }

    private static async Task<int> EjecucionesAsync(FabricaApi fabrica)
    {
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.EjecucionesAgente.CountAsync();
    }

    private static Task<HttpResponseMessage> Pegar(HttpClient http, int envioId, string? preguntas) =>
        http.PostAsJsonAsync($"/api/envios/{envioId}/preguntas", new { preguntas });

    private static async Task<JsonElement> Problema(HttpResponseMessage respuesta, HttpStatusCode codigo)
    {
        Assert.Equal(codigo, respuesta.StatusCode);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType?.MediaType);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task DesdeElMovil_403SinLeerElCuerpoNiEncolarNada()
    {
        await using var fabrica = Fabrica(CanalPeticion.Remoto);
        var http = fabrica.CreateClient();
        var envioId = await SolicitudAsync(fabrica);

        var problema = await Problema(await Pegar(http, envioId, "¿Una?"), HttpStatusCode.Forbidden);
        var ver = await http.GetAsync($"/api/envios/{envioId}/preguntas/1", TestContext.Current.CancellationToken);

        Assert.Equal(DisponibilidadAgentes.MensajeSoloPc, problema.GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, ver.StatusCode);
        Assert.Equal(0, await EjecucionesAsync(fabrica));
    }

    [Fact]
    public async Task Pegar_Responder_YVerLasRespuestas_ConUnaEnMarcha409_SinPreguntas400_YDeOtraSolicitud404()
    {
        await using var fabrica = Fabrica();
        var http = fabrica.CreateClient();
        var envioId = await SolicitudAsync(fabrica);
        var otraId = await SolicitudAsync(fabrica);

        var vacia = await Problema(await Pegar(http, envioId, " \n "), HttpStatusCode.BadRequest);
        Assert.Equal(["preguntas"], vacia.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        Assert.Equal(0, await EjecucionesAsync(fabrica));

        // La primera no termina: pegar otras da 409 con la que está en marcha.
        Falso(fabrica).Programar(TareaAgente.ResponderFormulario, new RespuestaFalsa(ModoFalso.NoResponde));
        var primera = await Pegar(http, envioId, "¿Una?");
        Assert.Equal(HttpStatusCode.Accepted, primera.StatusCode);
        var primeraId = (await primera.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("id").GetInt32();
        Assert.Equal($"/api/agentes/ejecuciones/{primeraId}", primera.Headers.Location?.AbsolutePath);
        var enMarcha = await Problema(await Pegar(http, envioId, "¿Otra?"), HttpStatusCode.Conflict);
        Assert.Equal((CodigosEnvio.PreguntasEnMarcha, AgentesService.MensajePreguntasEnMarcha, primeraId),
            (enMarcha.GetProperty("codigo").GetString(), enMarcha.GetProperty("detail").GetString(), enMarcha.GetProperty("ejecucionId").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync($"/api/agentes/ejecuciones/{primeraId}/cancelar", new { }, cancellationToken: TestContext.Current.CancellationToken)).StatusCode);
        await Esperar.HastaAsync(() => http.GetFromJsonAsync<JsonElement>($"/api/agentes/ejecuciones/{primeraId}"),
            e => e.GetProperty("estado").GetString() == "Cancelada", e => $"Sigue en {e.GetProperty("estado")}.");

        Falso(fabrica).Programar(TareaAgente.ResponderFormulario, new RespuestaFalsa(Salida: JsonSerializer.SerializeToElement(new
        {
            respuestas = new[] { new { numero = 1, respuesta = "Sí", fuente = "Perfil", cita = "Zona: Málaga o remoto.", necesitaTuAyuda = false, motivo = (string?)null } }
        })));
        var segunda = await Pegar(http, envioId, "1. ¿Trabajarías en remoto?\n2. ¿Cuál es tu expectativa salarial?");
        Assert.Equal(HttpStatusCode.Accepted, segunda.StatusCode);
        var segundaId = (await segunda.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("id").GetInt32();
        var resultado = await Esperar.HastaAsync(() => http.GetFromJsonAsync<JsonElement>($"/api/envios/{envioId}/preguntas/{segundaId}"),
            r => r.GetProperty("estado").GetString() == "Ok", r => $"Sigue en {r.GetProperty("estado")}.");

        Assert.Equal(
            [
                ("¿Trabajarías en remoto?", "Propuesta", "Sí", "Perfil"),
                ("¿Cuál es tu expectativa salarial?", "NecesitaTuRespuesta", null, null)
            ],
            resultado.GetProperty("respuestas").EnumerateArray().Select(r => (r.GetProperty("pregunta").GetString(),
                r.GetProperty("estado").GetString(), r.GetProperty("respuesta").GetString(), r.GetProperty("fuente").GetString())));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/envios/{otraId}/preguntas/{segundaId}", TestContext.Current.CancellationToken)).StatusCode);
        var noExiste = await Problema(await Pegar(http, 999, "¿Una?"), HttpStatusCode.NotFound);
        Assert.Equal("Ya no se encuentra esta solicitud.", noExiste.GetProperty("detail").GetString());
        // La que quedó Cancelada no se puede reintentar: sus preguntas solo estaban en memoria.
        var cancelada = await http.GetFromJsonAsync<JsonElement>($"/api/agentes/ejecuciones/{primeraId}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(cancelada.GetProperty("puedeReintentar").GetBoolean());
        Assert.Equal(2, await EjecucionesAsync(fabrica));
    }

    /// <summary>Una ResponderFormulario ya terminada de la solicitud, con estas respuestas si acaba bien.</summary>
    private static async Task<int> TerminadaAsync(FabricaApi fabrica, int envioId, bool ok, params RespuestaFormularioDto[] respuestas)
    {
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var ahora = DateTime.UtcNow;
        var ejecucion = EjecucionAgente.Nueva(TareaAgente.ResponderFormulario, "{}", 0.30m, 300, null, ahora);
        ejecucion.EnvioId = envioId;
        ejecucion.Empezar(ahora, null, null);
        if (ok) ejecucion.Terminar(ahora, 0.01m, 1, null, "Respondidas.", ManejadorResponderFormulario.Guardar(respuestas), null, null);
        else ejecucion.Fallar(ahora, "Claude ha fallado.");
        db.EjecucionesAgente.Add(ejecucion);
        await db.SaveChangesAsync();
        return ejecucion.Id;
    }

    private static RespuestaFormularioDto Propuesta(int numero, string pregunta, string respuesta) =>
        new(numero, pregunta, EstadoRespuestaFormulario.Propuesta, respuesta, FuenteRespuesta.Perfil, "Zona: Málaga o remoto.", null);

    [Fact]
    public async Task Ultima_DesdeElMovil_LasDeLaUltimaQueTerminoBienDeEsaSolicitud_204SinNinguna_Y404SiNoExiste()
    {
        await using var fabrica = Fabrica(CanalPeticion.Remoto);
        var http = fabrica.CreateClient();
        var envioId = await SolicitudAsync(fabrica);
        var otraId = await SolicitudAsync(fabrica);
        var sinNingunaId = await SolicitudAsync(fabrica);
        await TerminadaAsync(fabrica, envioId, true, Propuesta(1, "¿Vieja?", "No"));
        var buenaId = await TerminadaAsync(fabrica, envioId, true, Propuesta(1, "¿Trabajarías en remoto?", "Sí"),
            new RespuestaFormularioDto(2, "¿Cuál es tu expectativa salarial?", EstadoRespuestaFormulario.NecesitaTuRespuesta, null, null, null,
                "El salario lo contestas tú."));
        // Una que falló después y otra de otra solicitud no cambian lo que se ve.
        await TerminadaAsync(fabrica, envioId, false);
        await TerminadaAsync(fabrica, otraId, true, Propuesta(1, "¿De otra?", "Otra"));
        var antes = await EjecucionesAsync(fabrica);

        var ultima = await http.GetAsync($"/api/envios/{envioId}/preguntas/ultima", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ultima.StatusCode);
        var cuerpo = await ultima.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((buenaId, envioId, "Ok"), (cuerpo.GetProperty("ejecucionId").GetInt32(), cuerpo.GetProperty("envioId").GetInt32(),
            cuerpo.GetProperty("estado").GetString()));
        Assert.Equal(
            [
                ("¿Trabajarías en remoto?", "Propuesta", "Sí", null),
                ("¿Cuál es tu expectativa salarial?", "NecesitaTuRespuesta", null, "El salario lo contestas tú.")
            ],
            cuerpo.GetProperty("respuestas").EnumerateArray().Select(r => (r.GetProperty("pregunta").GetString(),
                r.GetProperty("estado").GetString(), r.GetProperty("respuesta").GetString(), r.GetProperty("motivo").GetString())));

        Assert.Equal(HttpStatusCode.NoContent, (await http.GetAsync($"/api/envios/{sinNingunaId}/preguntas/ultima", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/envios/999/preguntas/ultima", TestContext.Current.CancellationToken)).StatusCode);
        // Lo demás sigue cerrado al móvil: ni la ejecución por su id ni las tareas de los agentes.
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"/api/envios/{envioId}/preguntas/{buenaId}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"/api/agentes/ejecuciones/{buenaId}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(antes, await EjecucionesAsync(fabrica));
    }

    [Fact]
    public async Task Ultima_EnLaDemo_PorElCanalPublico_204SinCuerpo()
    {
        await using var fabrica = new FabricaApi("Demo", canal: CanalPeticion.Publico);
        var http = fabrica.CreateClient();
        var envioId = await SolicitudAsync(fabrica);
        // La demo ya trae sus ejecuciones de ejemplo: solo se comprueba que no se añade ninguna.
        var antes = await EjecucionesAsync(fabrica);

        var ultima = await http.GetAsync($"/api/envios/{envioId}/preguntas/ultima", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, ultima.StatusCode);
        Assert.Empty(await ultima.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(antes, await EjecucionesAsync(fabrica));
    }
}
