using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Api.Errores;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Avisos;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Services.Estadisticas;
using RadarEmpleo.Services.Importacion;
using RadarEmpleo.Services.Movil;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Rastreos;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// appsettings.Local.json (opcional y fuera de git): rutas personales y la dirección del PC en Tailscale (Movil:DireccionRemota).
// Va después de appsettings.{Entorno}.json para poder pisarlo, pero ANTES de las variables de entorno
// y de la línea de comandos, para que «--RadarEmpleo:RutaBaseDatos=…» siempre mande. En la demo no se carga.
ConfiguracionLocal.Anadir(builder.Configuration);

// --- Opciones ---
builder.Services.Configure<OpcionesRadar>(builder.Configuration.GetSection(OpcionesRadar.Seccion));
builder.Services.Configure<OpcionesAgentes>(builder.Configuration.GetSection(OpcionesAgentes.Seccion));

// --- Base de datos: SQLite en %LOCALAPPDATA%\RadarEmpleo\radar.db (configurable) ---
// La ruta se lee al resolver las opciones (no al crear el builder) para que los tests puedan
// cambiarla con la configuración de WebApplicationFactory.
// RegistroErroresBaseDatos: las violaciones de un índice único (ya gestionadas: reintento o 409) bajan
// a Debug en el log en vez de salir como «fail:» con traza; cualquier otro error de BD sigue siendo error.
builder.Services.AddDbContextFactory<AppDbContext>((sp, o) =>
{
    var ruta = sp.GetRequiredService<IOptions<OpcionesRadar>>().Value.RutaBaseDatosEfectiva();
    Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
    // Con el constructor de la cadena: una ruta con «;Data Source=…» no puede colar otra BD (además se rechaza al arrancar).
    o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = ruta }.ToString());
    RegistroErroresBaseDatos.Configurar(o, sp.GetRequiredService<ILoggerFactory>());
});

// --- Servicios de la aplicación ---
builder.Services.AddSingleton<IClock, RelojSistema>();
// En la demo, sin volver a escribir el radar en cada cambio de un visitante.
builder.Services.AddScoped(ConfiguracionDemo.Candidaturas);
builder.Services.AddScoped<EmpresasService>();
builder.Services.AddScoped<ImportacionService>();
builder.Services.AddScoped<DocumentosService>();
builder.Services.AddScoped<PerfilService>();
builder.Services.AddScoped<PropuestasPerfilService>();
builder.Services.AddScoped<RastreosService>();
builder.Services.AddScoped<EstadisticasService>();
builder.Services.AddScoped<RecordatoriosService>();
// Services no referencia a Api: las rutas se construyen aquí a partir de las opciones.
builder.Services.AddSingleton(sp =>
    new RutasCurriculum(sp.GetRequiredService<IOptions<OpcionesRadar>>().Value.CarpetaCurriculum));
builder.Services.AddSingleton<ILectorCurriculum, LectorCurriculum>();
builder.Services.AddSingleton<IExportadorRadar, ExportadorRadarMd>();
// Lo que la app escribe en Curriculum, para que la foto de un Rastreo no lo tome por ajeno (FotoCurriculum).
builder.Services.AddSingleton<EscriturasDeLaApp>();
// El perfil es el único archivo original de Curriculum que la app escribe; sus copias van junto a la BD.
builder.Services.AddSingleton(sp =>
    new OpcionesEscritorPerfil(sp.GetRequiredService<IOptions<OpcionesRadar>>().Value.CarpetaCopiasPerfilEfectiva()));
builder.Services.AddSingleton<CopiasPerfil>();
builder.Services.AddSingleton<IEscritorPerfil, EscritorPerfil>();

// --- Agentes de Claude: una ejecución a la vez, con la BD como fuente de verdad ---
// Un manejador por tarea (IManejadorTarea): sin manejador, la tarea no se encola.
builder.Services.AddSingleton(sp => ConfiguracionAgentes.Opciones(
    sp.GetRequiredService<IOptions<OpcionesAgentes>>().Value, sp.GetRequiredService<IOptions<OpcionesRadar>>().Value));
builder.Services.AddSingleton(sp => ConfiguracionAgentes.Ejecutor(sp,
    sp.GetRequiredService<IOptions<OpcionesAgentes>>().Value, sp.GetRequiredService<IOptions<OpcionesRadar>>().Value));
builder.Services.AddSingleton(sp => ConfiguracionAgentes.Descargador(sp.GetRequiredService<IOptions<OpcionesAgentes>>().Value));
builder.Services.AddSingleton(sp => ConfiguracionAgentes.ConversorPdf(sp, sp.GetRequiredService<IOptions<OpcionesAgentes>>().Value));
builder.Services.AddSingleton<ComprobadorOfertaAbierta>();
builder.Services.AddScoped<IManejadorTarea, ManejadorAnalizarEncaje>();
builder.Services.AddScoped<IManejadorTarea, ManejadorExtraerRegistro>();
builder.Services.AddScoped<IManejadorTarea, ManejadorRastreo>();
builder.Services.AddScoped<IManejadorTarea, ManejadorRedactar>();
builder.Services.AddScoped<IManejadorTarea, ManejadorRevisar>();
// Deja los documentos de una preparación Lista en la carpeta de la semana y en la ficha (Revisar y «Usarla igualmente»).
builder.Services.AddSingleton<PublicadorPreparacion>();
builder.Services.AddScoped<IManejadorTarea, ManejadorMejorarPerfil>();
// Propone respuestas a las preguntas de un formulario desde la hoja de envíos (F10b).
builder.Services.AddScoped<IManejadorTarea, ManejadorResponderFormulario>();
builder.Services.AddSingleton<BloqueoCompartido>();
builder.Services.AddSingleton<GuardiaCola>();
builder.Services.AddSingleton<ColaEjecuciones>();
// Lleva las preparaciones de CV y carta (F8) por sus pasos sobre la cola.
builder.Services.AddSingleton<OrquestadorPreparacion>();
builder.Services.AddScoped<AgentesService>();
builder.Services.AddSingleton(ConfiguracionDemo.Preparacion);
builder.Services.AddSingleton<CatalogoCvs>();
builder.Services.AddScoped<PreparacionesService>();
// La cola solo en Local: en la demo no se construye.
builder.Services.AddSingleton<IHostedService>(ConfiguracionDemo.ColaDeAgentes);
builder.Services.AddSingleton<IClasificadorCanal, ClasificadorCanalKestrel>();
// Los móviles vinculados (F12): singleton por el código del QR pendiente, que solo vive en memoria.
builder.Services.Configure<OpcionesMovil>(builder.Configuration.GetSection(OpcionesMovil.Seccion));
builder.Services.AddSingleton<DispositivosMovilService>();
// En Local, la dirección del PC en Tailscale entra en AllowedHosts (tailscale serve conserva el Host del móvil).
ConfiguracionLocal.PermitirDireccionRemota(builder.Services);
builder.Services.AddScoped<DisponibilidadAgentes>();

// --- Correo (F9): la cuenta de Outlook.com de Eduardo con MSAL y el envío con Graph (o los falsos de las pruebas) ---
ConfiguracionCorreo.Registrar(builder.Services, builder.Configuration);
// Los borradores de los correos de las candidaturas, con los PDF de su preparación como adjuntos.
builder.Services.AddSingleton<LectorAdjuntos>();
// Un solo «Enviar correo» a la vez en todo el proceso.
builder.Services.AddSingleton<GuardiaEnvios>();
// Los avisos del borrador solo nombran «Ya lo he corregido» si quien pregunta tiene el botón.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IBotonCorregir, BotonCorregirPeticion>();
builder.Services.AddScoped<EnviosService>();
// «Ya lo he corregido»: vuelve a sacar el PDF de un .docx corregido a mano.
builder.Services.AddScoped<DocumentoCorregidoService>();
// Los avisos al móvil (F12): el resumen del día por Web Push. En la demo, apagados.
ConfiguracionAvisos.Registrar(builder.Services, builder.Configuration);

// En la demo, Claude, Word, la descarga de ofertas, MSAL y Graph se resuelven apagados (después de registrarlos).
ConfiguracionDemo.ApagarServiciosPeligrosos(builder.Services);

// --- Datos inventados de la demo: se siembran al arrancar y cada hora, solo en Demo (el sembrador se niega en Local) ---
builder.Services.AddSingleton(ConfiguracionDemo.OpcionesSiembra);
builder.Services.AddSingleton<PreparadorCarpetaDemo>();
builder.Services.AddSingleton<SembradorDemo>();
builder.Services.AddSingleton<IHostedService>(ConfiguracionDemo.Resembrado);
// Los topes de filas de la demo (en Local, ninguno).
builder.Services.AddSingleton(ConfiguracionDemo.Limites);

// --- Canal por el NOMBRE del endpoint: cada conexión de «Local», «Remoto» o «Publico» (la demo) lleva su marca ---
// Sin la cabecera «Server: Kestrel»: no dice con qué servidor está hecha.
builder.WebHost.ConfigureKestrel((contexto, kestrel) =>
{
    kestrel.AddServerHeader = false;
    kestrel
        .Configure(ConfiguracionDemo.SeccionKestrel(contexto.Configuration))
        .Endpoint("Local", e => e.ListenOptions.Use(ClasificadorCanalKestrel.MarcarCanal(CanalPeticion.Local)))
        .Endpoint("Remoto", e => e.ListenOptions.Use(ClasificadorCanalKestrel.MarcarCanal(CanalPeticion.Remoto)))
        .Endpoint("Publico", e => e.ListenOptions.Use(ClasificadorCanalKestrel.MarcarCanal(CanalPeticion.Publico)));
});

// --- API: controladores, enums como texto en JSON, ProblemDetails, 400 en español y 409 para reglas de negocio ---
// Enums SOLO como texto: con allowIntegerValues: false, {"estado":99} o "modalidad":42 dan 400 en vez
// de colarse en la BD. Se configura en los dos sitios: MVC (controladores) y ConfigureHttpJsonOptions
// (el generador de OpenAPI toma estas; sin ellas, los enums saldrían como enteros en el esquema).
builder.Services.AddControllers(o =>
    {
        // Claves de los errores con el nombre del JSON («estado», no «Estado»).
        o.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider());
        RespuestasValidacion.TraducirMensajes(o.ModelBindingMessageProvider);
    })
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        // Los mensajes de System.Text.Json traen nombres de clases internas: no se exponen.
        o.AllowInputFormatterExceptionMessages = false;
    })
    .ConfigureApiBehaviorOptions(o =>
    {
        o.InvalidModelStateResponseFactory = RespuestasValidacion.CrearRespuesta;
        o.ClientErrorMapping[StatusCodes.Status404NotFound].Title = "No se ha encontrado.";
        o.ClientErrorMapping[StatusCodes.Status400BadRequest].Title = "La petición no es correcta.";
    });
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)));
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = RespuestasValidacion.TraducirTitulo);
builder.Services.AddExceptionHandler<ManejadorExcepciones>();
builder.Services.AddHealthChecks().AddCheck<ComprobacionBaseDatos>("base-datos");
// En la demo, con el servidor ya escuchando: solo por «Publico».
builder.Services.AddHostedService<ComprobacionEscuchaDemo>();
builder.Services.AddOpenApi();
// En la demo publicada: un limitador de peticiones por IP (solo en Demo).
ProteccionDemo.Registrar(builder.Services);
// La web de wwwroot: index.html y el service worker, sin caché (para enterarse de una versión nueva).
builder.Services.Configure<StaticFileOptions>(ArchivosWeb.Configurar);

var app = builder.Build();

// Lo primero, antes de leer ninguna opción: en la demo, fuera appsettings.Local.json aunque se añadiera al principio.
ConfiguracionLocal.QuitarEnDemo((IConfigurationManager)app.Configuration);
ConfiguracionDemo.ExigirModoValido(app.Configuration);

// Antes de abrir la BD: en Local, un AllowedHosts concreto; la demo, en Production, con su BD y su Curriculum, solo por «Publico», sin agentes y con los
// servicios peligrosos apagados; una ruta que parezca una cadena de conexión no se admite, y el ejecutor y el correo
// falsos nunca con la BD por defecto ni en la demo.
ConfiguracionDemo.ExigirArranqueSeguro(app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value,
    app.Services.GetRequiredService<IOptions<OpcionesAgentes>>().Value, app.Configuration, app.Environment.EnvironmentName);
ConfiguracionDemo.ExigirServiciosApagados(app.Services);
app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value.ExigirRutaBaseDatosValida();
app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value.ExigirCopiasPerfilFueraDeCurriculum();
ConfiguracionAgentes.ExigirFalsoPermitido(app.Services.GetRequiredService<IOptions<OpcionesAgentes>>().Value,
    app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value);
ConfiguracionAgentes.ExigirModeloValido(app.Services.GetRequiredService<IOptions<OpcionesAgentes>>().Value);
ConfiguracionCorreo.ExigirValida(app.Services.GetRequiredService<OpcionesCorreo>(),
    app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value);
ConfiguracionAvisos.ExigirValida(app.Services.GetRequiredService<OpcionesAvisos>(),
    app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value);
if (ConfiguracionCorreo.AvisoCarpetaToken(app.Services.GetRequiredService<OpcionesCorreo>()) is { } avisoCorreo)
    app.Logger.LogWarning("{Aviso}", avisoCorreo);
if (!app.Services.GetRequiredService<OpcionesPreparacion>().Configurado)
    app.Logger.LogWarning("{Aviso}", OpcionesPreparacion.AvisoSinNombre);

// Crea la base de datos si no existe y aplica las migraciones pendientes, con una copia de la BD al lado antes de
// tocarla (una migración cortada a medias no se deshace sola). Si la copia falla, no se migra y la app no arranca.
using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    using var db = factory.CreateDbContext();
    var copia = MigracionConCopia.Migrar(db,
        scope.ServiceProvider.GetRequiredService<IOptions<OpcionesRadar>>().Value.RutaBaseDatosEfectiva(),
        scope.ServiceProvider.GetRequiredService<IClock>().AhoraUtc);
    if (copia is not null)
        app.Logger.LogInformation("Base de datos actualizada. La de antes queda en {Copia}.", copia);

    // En la demo, la BD y su Curriculum se vuelven a sembrar con datos inventados. Una Curriculum con archivos que no lleva
    // la marca de la demo, o con enlaces, no se toca y la demo no arranca. Sin radar sí arranca: se apunta y se vuelve a
    // escribir al resembrar. Después se compacta la BD.
    if (ConfiguracionDemo.EsDemo(scope.ServiceProvider))
    {
        if (!await scope.ServiceProvider.GetRequiredService<SembradorDemo>().SembrarAsync())
            app.Logger.LogWarning("{Aviso}", SembradorDemo.MensajeSinRadar);
        await ResembradoDemo.CompactarAsync(factory, app.Logger);
    }

    // Temporales del radar y del perfil que dejó una escritura cortada. Nunca debe impedir el arranque.
    try
    {
        scope.ServiceProvider.GetRequiredService<IExportadorRadar>().LimpiarTemporalesHuerfanos();
        scope.ServiceProvider.GetRequiredService<IEscritorPerfil>().LimpiarTemporalesHuerfanos();
    }
    catch (Exception error)
    {
        app.Logger.LogWarning("No se han podido limpiar los temporales del radar y del perfil ({Fallo}).", DatosEnLog.Fallo(error));
    }

    // Los correos que se estaban enviando cuando se cerró la API quedan sin confirmar: Eduardo mira si salieron. Toma ya
    // la exclusión de la BD (la de la cola de agentes, que el procesador volverá a pedir y ya tendrá); si la lleva otra
    // API, no toca nada.
    try
    {
        await scope.ServiceProvider.GetRequiredService<EnviosService>().RecuperarAsync();
    }
    catch (Exception error)
    {
        app.Logger.LogError("No se han podido revisar los correos que se estaban enviando ({Fallo}).", DatosEnLog.Fallo(error));
    }
}

// Lo primero: las cabeceras de seguridad también van en las respuestas de error.
app.UseCabecerasSeguridad();
app.UseExceptionHandler();
app.UseStatusCodePages();
// En la demo: la IP real detrás del proxy, el cuerpo de 64 KB como mucho y el limitador por IP. En Local, nada.
ProteccionDemo.Usar(app);
// Solo en Local (la demo no tiene remoto ni Tailscale), F12: lo que llega por Funnel o no llega ni por el canal del PC ni
// por el del móvil, 403; por el remoto (el móvil), /api y /health solo con el token de un móvil vinculado.
if (app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value.Modo == ModoEjecucion.Local)
{
    app.UseMiddleware<GuardiaCanalesMiddleware>();
    app.UseMiddleware<TokenMovilMiddleware>();
}

// Documentación de la API: /openapi/v1.json y la interfaz de Scalar en /scalar. Solo en Development, en modo Local Y
// solo por el endpoint «Local»: «dotnet run» arranca en Development, así que el entorno solo no basta; por el remoto (el
// móvil), el público o con el canal desconocido dan 404, como si no existieran. En Production y en la demo no se sirven.
if (app.Environment.IsDevelopment() && app.Services.GetRequiredService<IOptions<OpcionesRadar>>().Value.Modo == ModoEjecucion.Local)
{
    app.Use(async (http, siguiente) =>
    {
        var ruta = http.Request.Path;
        if ((ruta.StartsWithSegments("/openapi") || ruta.StartsWithSegments("/scalar"))
            && http.RequestServices.GetRequiredService<IClasificadorCanal>().Canal(http) != CanalPeticion.Local)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await siguiente(http);
    });
    app.MapOpenApi();
    app.MapScalarApiReference(o => o.WithTitle("RadarEmpleo API"));
}

app.MapHealthChecks("/health");
app.MapControllers();

// La app de Angular compilada en wwwroot (la imagen de la demo la trae): «/» da index.html y recargar «/tablero» también.
// Una ruta de la API que no existe sigue dando 404. Sin index.html en la carpeta (con «dotnet run» y «ng serve», o si
// alguien la ha dejado vacía), no se sirve nada. Se mira el archivo y no la carpeta: UseWebRoot la crea si no existe.
if (app.Environment.WebRootPath is { } raizWeb && File.Exists(Path.Combine(raizWeb, "index.html")))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapFallback("/api/{**resto}", () => Results.NotFound());
    app.MapFallbackToFile("index.html");
}

app.Run();

/// <summary>Visible para <c>WebApplicationFactory&lt;Program&gt;</c> en los tests de integración.</summary>
public partial class Program;
