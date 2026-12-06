using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="DocumentoCorregidoService"/> («Ya lo he corregido») sobre SQLite en memoria, una carpeta Curriculum temporal
/// y el <see cref="ConversorPdfFalso"/>: nunca se abre Word.
/// </summary>
public sealed class DocumentoCorregidoServiceTests : ArnesSqliteTests, IDisposable
{
    private const string Cuenta = "ana.ejemplo@example.com";
    private static readonly string Semana = CarpetasSemana.Nombre(AhoraInicial);
    private static readonly string CarpetaSemana = $"Candidaturas/{Semana}";
    private static readonly string RutaCv = $"{CarpetaSemana}/CV_Ana_Ejemplo_NET_Inditec.pdf";
    private static readonly string RutaCarta = $"{CarpetaSemana}/Carta_Presentacion_Ana_Ejemplo_Inditec.pdf";
    private static readonly byte[] PdfViejo = Encoding.ASCII.GetBytes("%PDF-1.7\nviejo\n%%EOF");
    private static readonly byte[] PdfNuevo = ConversorPdfFalso.PdfEnBlanco(1);
    private static readonly DateTime FechaPublicacion = AhoraInicial.AddDays(-1);

    private const string Informe = """
        {"fallos":[],"sugerencias":[],"revisarAMano":[{"documento":"CV","tramo":"p3.t1","texto":"La fecha del título está mal."},{"documento":"Carta","tramo":null,"texto":"Falta la firma."}]}
        """;

    private readonly string _base = Path.Combine(Path.GetTempPath(), $"radar-corregido-{Guid.NewGuid():N}");
    private readonly string _carpeta;
    private readonly ConversorPdfFalso _conversor = new();
    private readonly GuardiaEnvios _guardia = new();
    private readonly OpcionesCorreo _opciones = new() { ClientId = "id-de-prueba" };

    public DocumentoCorregidoServiceTests()
    {
        _carpeta = Path.Combine(_base, "Curriculum");
        Directory.CreateDirectory(_carpeta);
    }

    void IDisposable.Dispose()
    {
        Directory.Delete(_base, recursive: true);
        _guardia.Dispose();
        Dispose();
    }

    private readonly EscriturasDeLaApp _escrituras = new();

    private DocumentoCorregidoService Servicio() =>
        new(Factory, Reloj, new RutasCurriculum(_carpeta), _conversor, _guardia, Lector(), Exportador,
            new RegistroEnMemoria<DocumentoCorregidoService>(), _escrituras);

    private LectorAdjuntos Lector() => new(new RutasCurriculum(_carpeta), _opciones);

    private static string Hash(byte[] contenido) => Convert.ToHexStringLower(SHA256.HashData(contenido));

    private string Ruta(string relativa) => Path.GetFullPath(Path.Combine(_carpeta, relativa));

    private void Escribir(string relativa, byte[] contenido)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Ruta(relativa))!);
        File.WriteAllBytes(Ruta(relativa), contenido);
    }

    private sealed record Preparada(int CandidaturaId, int PreparacionId, int CvId, int CartaId);

    /// <summary>
    /// Candidatura Preparada con su preparación Lista, sus PDF publicados y los .docx al lado, guardados después de publicar
    /// (corregidos a mano) salvo con <paramref name="docxGuardado"/> a false.
    /// </summary>
    private async Task<Preparada> PreparadaAsync(bool conDocx = true, bool docxGuardado = true, string informe = Informe)
    {
        await using var db = CreateContext();
        var empresa = new Empresa { Nombre = "Inditec", NombreNormalizado = "inditec" };
        var candidatura = Candidatura.Nueva(empresa, "Backend .NET", AhoraInicial.AddDays(-3), Origen.Manual);
        candidatura.CambiarEstado(EstadoCandidatura.Preparada, FechaPublicacion, Origen.Agente);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        var preparacion = Preparacion.Nueva(candidatura.Id, "CV_Ana.docx", "NET", true, Semana, FechaPublicacion);
        preparacion.EmpezarRedaccion(FechaPublicacion);
        preparacion.PasarARevision(FechaPublicacion, null, null, null);
        preparacion.Aprobar(FechaPublicacion, informe);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();

        Documento Vincular(TipoDocumento tipo, string relativa)
        {
            Escribir(relativa, PdfViejo);
            if (conDocx)
            {
                var docx = Path.ChangeExtension(relativa, ".docx");
                Escribir(docx, Encoding.ASCII.GetBytes($"docx {tipo}"));
                File.SetLastWriteTimeUtc(Ruta(docx), docxGuardado ? FechaPublicacion.AddHours(1) : FechaPublicacion.AddMinutes(-1));
            }
            var documento = candidatura.VincularDocumento(tipo, Path.GetFileName(relativa), relativa, OrigenDocumento.Preparacion,
                FechaPublicacion, Hash(PdfViejo));
            documento.PreparacionId = preparacion.Id;
            return documento;
        }
        var cv = Vincular(TipoDocumento.CV, RutaCv);
        var carta = Vincular(TipoDocumento.Carta, RutaCarta);
        await db.SaveChangesAsync();
        return new Preparada(candidatura.Id, preparacion.Id, cv.Id, carta.Id);
    }

    private async Task<Envio> BorradorAsync(Preparada p)
    {
        await using var db = CreateContext();
        var envio = Envio.Nuevo(p.CandidaturaId, p.PreparacionId, Cuenta, "rrhh@example.com", "Candidatura", "Hola",
            [new AdjuntoEnvio(p.CvId, "CV_Ana_Ejemplo_NET_Inditec.pdf", PdfViejo.Length, Hash(PdfViejo))], AhoraInicial);
        db.Envios.Add(envio);
        await db.SaveChangesAsync();
        return envio;
    }

    private async Task<Documento> DocumentoAsync(int id)
    {
        await using var db = CreateContext();
        return await db.Documentos.AsNoTracking().SingleAsync(d => d.Id == id);
    }

    [Fact]
    public async Task Corregir_el_cv_vuelve_a_sacar_el_pdf_y_guarda_su_hash_su_fecha_y_una_nota()
    {
        var p = await PreparadaAsync();
        Reloj.Avanzar(TimeSpan.FromHours(2));

        Assert.True(await Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        Assert.Equal(PdfNuevo, File.ReadAllBytes(Ruta(RutaCv)));
        Assert.Equal(Encoding.ASCII.GetBytes("docx CV"), File.ReadAllBytes(Ruta(Path.ChangeExtension(RutaCv, ".docx"))));
        Assert.Equal(PdfViejo, File.ReadAllBytes(Ruta(RutaCarta)));
        Assert.Equal([Path.ChangeExtension(RutaCv, ".pdf")], Directory.GetFiles(Ruta(CarpetaSemana), "CV_*.pdf")
            .Select(r => $"{CarpetaSemana}/{Path.GetFileName(r)}"));
        var cv = await DocumentoAsync(p.CvId);
        Assert.Equal(Hash(PdfNuevo), cv.HashSha256);
        Assert.Equal(Reloj.AhoraUtc, cv.FechaAlta);
        Assert.Equal(Hash(PdfViejo), (await DocumentoAsync(p.CartaId)).HashSha256);
        // Apuntado para la foto de un Rastreo en marcha, con el hash del PDF nuevo; la carta no se ha tocado.
        Assert.Equal(Hash(PdfNuevo), _escrituras.HashDesde(RutaCv, 0));
        Assert.Null(_escrituras.HashDesde(RutaCarta, 0));
        Assert.Single(_conversor.Llamadas);
        Assert.False(_conversor.Llamadas[0].Docx.StartsWith(_carpeta, StringComparison.OrdinalIgnoreCase));

        await using var db = CreateContext();
        var nota = Assert.Single(await db.Notas.AsNoTracking().Where(n => n.CandidaturaId == p.CandidaturaId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("Has corregido a mano el CV: la app ha vuelto a sacar «CV_Ana_Ejemplo_NET_Inditec.pdf» de " +
                     "«CV_Ana_Ejemplo_NET_Inditec.docx» y es el que se adjunta.", nota.Texto);
        var preparacion = await db.Preparaciones.AsNoTracking().SingleAsync(x => x.Id == p.PreparacionId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(EstadoPreparacion.Lista, preparacion.Estado);
        var informe = InformePreparacion.Leer(preparacion.InformeRevisorJson)!;
        Assert.Equal([new AvisoAMano(TipoDocumento.Carta, null, "Falta la firma.")], informe.RevisarAMano);
        Assert.Equal(1, Exportador.Llamadas);
        // El PDF nuevo es adjuntable: el lector lo acepta con su hash.
        var leidos = Lector().Leer(preparacion, await db.Documentos.AsNoTracking().ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(Hash(PdfNuevo), leidos.Single(l => l.Tipo == TipoDocumento.CV).Adjunto.Sha256);
    }

    [Fact]
    public async Task Los_avisos_sin_documento_se_quitan_cuando_ya_se_han_corregido_el_cv_y_la_carta()
    {
        const string ConAvisoSinDocumento = """
            {"fallos":[],"sugerencias":[],"revisarAMano":[{"documento":"CV","tramo":null,"texto":"La fecha del título."},{"documento":null,"tramo":null,"texto":"Revisa el teléfono."}]}
            """;
        var p = await PreparadaAsync(informe: ConAvisoSinDocumento);
        Reloj.Avanzar(TimeSpan.FromHours(2));

        Assert.True(await Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));
        // Falta la carta: el aviso sin documento puede ser suyo
        Assert.Equal([new AvisoAMano(null, null, "Revisa el teléfono.")], (await InformeAsync()).RevisarAMano);

        Assert.True(await Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.Carta, FechaPublicacion, TestContext.Current.CancellationToken));
        var informe = await InformeAsync();
        Assert.Empty(informe.RevisarAMano);
        Assert.Equal([TipoDocumento.CV, TipoDocumento.Carta], informe.Corregidos);
    }

    private async Task<InformePreparacion> InformeAsync()
    {
        await using var db = CreateContext();
        return InformePreparacion.Leer((await db.Preparaciones.AsNoTracking().SingleAsync()).InformeRevisorJson)!;
    }

    [Fact]
    public async Task Con_un_borrador_su_hash_cambia_y_lleva_el_adjunto_nuevo()
    {
        var p = await PreparadaAsync();
        var borrador = await BorradorAsync(p);

        Assert.True(await Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        await using var db = CreateContext();
        var envio = await db.Envios.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(EstadoEnvio.EsperaTuOk, envio.Estado);
        Assert.NotEqual(borrador.HashResumen, envio.HashResumen);
        Assert.Equal([new AdjuntoEnvio(p.CvId, "CV_Ana_Ejemplo_NET_Inditec.pdf", PdfNuevo.Length, Hash(PdfNuevo))], envio.LeerAdjuntos());
        Assert.Equal(ResumenEnvio.Hash(Cuenta, "rrhh@example.com", "Candidatura", "Hola", envio.LeerAdjuntos()), envio.HashResumen);
    }

    [Fact]
    public async Task El_borrador_conserva_el_error_de_un_intento_anterior_y_no_queda_nada_en_la_carpeta_temporal()
    {
        var p = await PreparadaAsync();
        await BorradorAsync(p);
        await using (var db = CreateContext())
        {
            var envio = await db.Envios.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            envio.EmpezarEnvio(Cuenta, AhoraInicial);
            envio.Rechazar("Outlook no lo ha aceptado.", AhoraInicial);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.True(await Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        await using var otra = CreateContext();
        var borrador = await otra.Envios.AsNoTracking().SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoEnvio.EsperaTuOk, "Outlook no lo ha aceptado."), (borrador.Estado, borrador.Error));
        Assert.Equal(Hash(PdfNuevo), borrador.LeerAdjuntos().Single().Sha256);
        var temporal = Path.GetDirectoryName(_conversor.Llamadas.Single().Docx)!;
        Assert.StartsWith(Path.Combine(Path.GetTempPath(), "RadarEmpleo-corregido"), temporal, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(temporal));
    }

    [FactSoloWindows("En Linux un archivo abierto no impide sustituirlo.")]
    public async Task Con_el_pdf_abierto_en_otro_programa_da_409_y_deja_el_original_intacto()
    {
        var p = await PreparadaAsync();

        ReglaNegocioException error;
        using (new FileStream(Ruta(RutaCv), FileMode.Open, FileAccess.Read, FileShare.None))
            error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
                Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion));

        Assert.Equal(CodigosPreparacion.NoCorregible, error.Codigo);
        Assert.Equal(DocumentoCorregidoService.MensajeNoSeSustituye, error.Message);
        await NadaCambiadoAsync(p);
        Assert.False(Directory.Exists(Path.GetDirectoryName(_conversor.Llamadas.Single().Docx)));
    }

    [Fact]
    public async Task Sin_el_docx_al_lado_da_409_y_no_cambia_nada()
    {
        var p = await PreparadaAsync(conDocx: false);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        Assert.Equal(CodigosPreparacion.NoCorregible, error.Codigo);
        Assert.Equal("No está «CV_Ana_Ejemplo_NET_Inditec.docx» al lado del PDF, en la carpeta de la semana: déjalo ahí con el " +
                     "mismo nombre y vuelve a intentarlo.", error.Message);
        await NadaCambiadoAsync(p);
    }

    [Theory]
    [InlineData(EstadoEnvio.Enviada)]
    [InlineData(EstadoEnvio.SinConfirmar)]
    public async Task Con_el_correo_enviado_o_sin_confirmar_da_409_EnvioActivo(EstadoEnvio estado)
    {
        var p = await PreparadaAsync();
        var borrador = await BorradorAsync(p);
        await using (var db = CreateContext())
        {
            var envio = await db.Envios.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            envio.EmpezarEnvio(Cuenta, AhoraInicial);
            if (estado == EstadoEnvio.Enviada) envio.MarcarEnviada(AhoraInicial);
            else envio.DejarSinConfirmar("No se sabe.", AhoraInicial);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        Assert.Equal(CodigosEnvio.Activo, error.Codigo);
        Assert.Equal(DocumentoCorregidoService.MensajeEnvioEnMarcha, error.Message);
        Assert.Equal(borrador.Id, error.Extensiones!["envioActivoId"]);
        await NadaCambiadoAsync(p);
    }

    [Theory]
    [InlineData(false, DocumentoCorregidoService.MensajePortalPendiente)]
    [InlineData(true, DocumentoCorregidoService.MensajePortalEnviada)]
    public async Task Con_una_solicitud_por_el_portal_abierta_o_enviada_da_409_EnvioActivo_con_su_mensaje(bool enviada, string mensaje)
    {
        var p = await PreparadaAsync();
        int envioId;
        await using (var db = CreateContext())
        {
            var envio = Envio.NuevoPorPortal(p.CandidaturaId, p.PreparacionId, CanalEnvio.LinkedIn, "https://www.linkedin.com/jobs/view/4000000004",
                [new AdjuntoEnvio(p.CvId, "CV.pdf", 100, new string('a', 64))], AhoraInicial);
            if (enviada) envio.YaLaHeEnviado(null, AhoraInicial);
            db.Envios.Add(envio);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            envioId = envio.Id;
        }

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        Assert.Equal((CodigosEnvio.Activo, mensaje, (object?)envioId), (error.Codigo, error.Message, error.Extensiones!["envioActivoId"]));
        await NadaCambiadoAsync(p);
    }

    [Fact]
    public async Task Con_la_candidatura_ya_enviada_da_409_YaEnviada()
    {
        var p = await PreparadaAsync();
        await using (var db = CreateContext())
        {
            var candidatura = await db.Candidaturas.Include(c => c.Recordatorios).SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            candidatura.CambiarEstado(EstadoCandidatura.Enviada, AhoraInicial, Origen.Manual);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        Assert.Equal(CodigosEnvio.YaEnviada, error.Codigo);
        await NadaCambiadoAsync(p);
    }

    [Fact]
    public async Task Con_otra_version_del_documento_da_409_PreparacionCambiada()
    {
        var p = await PreparadaAsync();

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion.AddSeconds(-1), TestContext.Current.CancellationToken));

        Assert.Equal(CodigosPreparacion.Cambiada, error.Codigo);
        Assert.Equal(DocumentoCorregidoService.MensajeCambiado, error.Message);
        await NadaCambiadoAsync(p);
    }

    [Fact]
    public async Task Sin_version_da_400()
    {
        var p = await PreparadaAsync();

        var error = await Assert.ThrowsAsync<ValidacionException>(() => Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, null, TestContext.Current.CancellationToken));

        Assert.Equal(DocumentoCorregidoService.CampoFechaAltaLeida, error.Campo);
        await NadaCambiadoAsync(p);
    }

    [Fact]
    public async Task Si_ocupa_dos_paginas_da_409_y_no_cambia_nada()
    {
        var p = await PreparadaAsync();
        _conversor.PaginasPdf = 2;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.Carta, FechaPublicacion, TestContext.Current.CancellationToken));

        Assert.Equal(CodigosPreparacion.NoCorregible, error.Codigo);
        Assert.Equal("Con la corrección, la carta ocupa más de una página: déjalo en una y vuelve a pulsar «Ya lo he corregido».", error.Message);
        await NadaCambiadoAsync(p);
    }

    [Fact]
    public async Task Con_el_word_sin_guardar_desde_que_se_preparo_da_409_y_no_convierte_nada()
    {
        var p = await PreparadaAsync(docxGuardado: false);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            Servicio().CorregirAsync(p.PreparacionId, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));

        Assert.Equal(CodigosPreparacion.NoCorregible, error.Codigo);
        Assert.Equal(DocumentoCorregidoService.MensajeWordSinCambios, error.Message);
        Assert.Empty(_conversor.Llamadas);
        await NadaCambiadoAsync(p);
    }

    [Fact]
    public async Task Una_preparacion_que_no_existe_da_false()
    {
        Assert.False(await Servicio().CorregirAsync(999, TipoDocumento.CV, FechaPublicacion, TestContext.Current.CancellationToken));
        Assert.Empty(_conversor.Llamadas);
    }

    private async Task NadaCambiadoAsync(Preparada p)
    {
        Assert.Equal(PdfViejo, File.ReadAllBytes(Ruta(RutaCv)));
        Assert.Equal(PdfViejo, File.ReadAllBytes(Ruta(RutaCarta)));
        Assert.Equal(Hash(PdfViejo), (await DocumentoAsync(p.CvId)).HashSha256);
        Assert.Equal(Hash(PdfViejo), (await DocumentoAsync(p.CartaId)).HashSha256);
        await using var db = CreateContext();
        Assert.Empty(await db.Notas.AsNoTracking().ToListAsync());
        Assert.Equal(Informe.Trim(), (await db.Preparaciones.AsNoTracking().SingleAsync()).InformeRevisorJson);
        Assert.Equal(0, Exportador.Llamadas);
        Assert.Empty(Directory.GetFiles(Ruta(CarpetaSemana), "*.tmp"));
    }
}
