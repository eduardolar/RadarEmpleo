using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>Cuándo se puede preparar un envío (<see cref="ReglasEnvio.Comprobar"/>) y el aviso de la misma empresa.</summary>
public class ReglasEnvioTests
{
    private static readonly DateTime Ahora = new(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);
    private static readonly AdjuntoEnvio Cv = new(7, "CV.pdf", 1000, new string('a', 64));
    private static readonly Empresa Inditec = new() { Id = 3, Nombre = "Inditec" };

    private static Candidatura Candidatura(EstadoCandidatura estado = EstadoCandidatura.Preparada, int id = 12, Empresa? empresa = null)
    {
        var c = RadarEmpleo.Domain.Candidatura.Nueva(empresa ?? Inditec, "Backend .NET", Ahora.AddDays(-40), Origen.Manual);
        c.Id = id;
        if (estado == EstadoCandidatura.Detectada) return c;
        if (estado is not (EstadoCandidatura.Descartada or EstadoCandidatura.Cerrada))
            c.CambiarEstado(EstadoCandidatura.Preparada, Ahora.AddDays(-40), Origen.Manual);
        if (estado != EstadoCandidatura.Preparada)
            c.CambiarEstado(estado, Ahora.AddDays(-40), Origen.Manual, estado == EstadoCandidatura.Descartada ? MotivoDescarte.Otro : null);
        Assert.Equal(estado, c.Estado);
        return c;
    }

    /// <summary>Una preparación de la candidatura 12: Lista desde <paramref name="lista"/>, en marcha o cancelada.</summary>
    private static Preparacion Preparacion(int id, DateTime? lista = null, bool activa = false, int candidaturaId = 12)
    {
        var p = RadarEmpleo.Domain.Preparacion.Nueva(candidaturaId, "CVs/CV.docx", "NET", false, "Semana", Ahora.AddDays(-2));
        p.Id = id;
        if (activa) return p;
        p.EmpezarRedaccion(Ahora.AddDays(-2));
        if (lista is { } cuando)
        {
            p.PasarARevision(cuando, null, null, null);
            p.Aprobar(cuando, null);
        }
        else
        {
            p.Cancelar(Ahora.AddDays(-1));
        }
        return p;
    }

    private static Envio Envio(int id, EstadoEnvio estado, int candidaturaId = 12, DateTime? cuando = null)
    {
        var momento = cuando ?? Ahora.AddDays(-1);
        var e = RadarEmpleo.Domain.Envio.Nuevo(candidaturaId, 1, "ana@hotmail.example", "rrhh@inditec.example", "Asunto", "Cuerpo", [Cv], momento);
        e.Id = id;
        if (estado == EstadoEnvio.EsperaTuOk) return e;
        if (estado == EstadoEnvio.Cancelada) { e.Cancelar(momento); return e; }
        e.EmpezarEnvio("ana@hotmail.example", momento);
        if (estado == EstadoEnvio.Enviada) e.MarcarEnviada(momento);
        if (estado is EstadoEnvio.SinConfirmar or EstadoEnvio.Fallido) e.DejarSinConfirmar("Sin respuesta", momento);
        if (estado == EstadoEnvio.Fallido) e.ConfirmarQueNoSalio(momento);
        Assert.Equal(estado, e.Estado);
        return e;
    }

    [Fact]
    public void Comprobar_DevuelveLaUltimaQueQuedoLista_AunqueHayaOtrasCanceladasOMasNuevas()
    {
        var vieja = Preparacion(1, lista: Ahora.AddHours(-5));
        var ultima = Preparacion(2, lista: Ahora.AddHours(-1));
        var cancelada = Preparacion(3);
        var deOtra = Preparacion(4, lista: Ahora, candidaturaId: 99);

        var elegida = ReglasEnvio.Comprobar(Candidatura(), [vieja, cancelada, ultima, deOtra],
            [Envio(8, EstadoEnvio.Cancelada), Envio(9, EstadoEnvio.Fallido), Envio(10, EstadoEnvio.EsperaTuOk, candidaturaId: 99)]);

        Assert.Same(ultima, elegida);
    }

    [Theory]
    [InlineData(EstadoEnvio.EsperaTuOk)]
    [InlineData(EstadoEnvio.Enviando)]
    [InlineData(EstadoEnvio.Enviada)]
    [InlineData(EstadoEnvio.SinConfirmar)]
    public void Comprobar_ConUnEnvioQueOcupa_Da409EnvioActivoConSuId_AntesQueNada(EstadoEnvio estado)
    {
        // Aunque la candidatura ya esté enviada y haya una preparación en marcha: el front abre el envío que hay.
        var error = Assert.Throws<ReglaNegocioException>(() => ReglasEnvio.Comprobar(Candidatura(EstadoCandidatura.Enviada),
            [Preparacion(1, activa: true)], [Envio(8, EstadoEnvio.Cancelada), Envio(9, estado)]));

        Assert.Equal(("Esta candidatura ya tiene un correo preparado, enviándose o enviado.", CodigosEnvio.Activo), (error.Message, error.Codigo));
        Assert.Equal(new Dictionary<string, object?> { ["envioActivoId"] = 9 }, error.Extensiones);
    }

    [Theory]
    [InlineData(EstadoCandidatura.Enviada, "Esta candidatura ya está enviada.", "YaEnviada")]
    [InlineData(EstadoCandidatura.Entrevista, "Esta candidatura ya está enviada.", "YaEnviada")]
    [InlineData(EstadoCandidatura.Oferta, "Esta candidatura ya está enviada.", "YaEnviada")]
    [InlineData(EstadoCandidatura.Detectada, "Solo se puede enviar una candidatura que está en «Preparada».", "CandidaturaNoPreparada")]
    [InlineData(EstadoCandidatura.Descartada, "Solo se puede enviar una candidatura que está en «Preparada».", "CandidaturaNoPreparada")]
    [InlineData(EstadoCandidatura.Cerrada, "Solo se puede enviar una candidatura que está en «Preparada».", "CandidaturaNoPreparada")]
    public void Comprobar_FueraDePreparada_Da409ConSuCodigo(EstadoCandidatura estado, string mensaje, string codigo)
    {
        var error = Assert.Throws<ReglaNegocioException>(() =>
            ReglasEnvio.Comprobar(Candidatura(estado), [Preparacion(1, lista: Ahora)], [Envio(8, EstadoEnvio.Fallido)]));

        Assert.Equal((mensaje, codigo, null), (error.Message, error.Codigo, error.Extensiones));
    }

    [Fact]
    public void Comprobar_ConUnaPreparacionEnMarcha_Da409PreparacionActivaConSuId_AunqueHayaOtraLista()
    {
        var error = Assert.Throws<ReglaNegocioException>(() =>
            ReglasEnvio.Comprobar(Candidatura(), [Preparacion(1, lista: Ahora), Preparacion(2, activa: true)], []));

        Assert.Equal(("Hay una preparación en marcha: espera a que termine para enviar.", "PreparacionActiva"), (error.Message, error.Codigo));
        Assert.Equal(new Dictionary<string, object?> { ["preparacionActivaId"] = 2 }, error.Extensiones);
    }

    [Fact]
    public void Comprobar_SinNingunaLista_Da409SinPreparacionLista()
    {
        var error = Assert.Throws<ReglaNegocioException>(() =>
            ReglasEnvio.Comprobar(Candidatura(), [Preparacion(1), Preparacion(2, lista: Ahora, candidaturaId: 99)], []));

        Assert.Equal(("Primero hace falta una preparación lista: el CV revisado es lo que se adjunta.", "SinPreparacionLista"),
            (error.Message, error.Codigo));
    }

    /// <summary>Otra candidatura de Inditec, enviada a mano en <paramref name="enviadaEn"/> si se da.</summary>
    private static Candidatura Otra(int id, string puesto, DateTime? enviadaEn = null)
    {
        var c = Candidatura(id: id);
        c.Puesto = puesto;
        if (enviadaEn is { } cuando) c.CambiarEstado(EstadoCandidatura.Enviada, cuando, Origen.Manual);
        return c;
    }

    [Fact]
    public void AvisoMismaEmpresa_ElMasRecienteDeOtraCandidaturaDeLaEmpresa_PorCorreo_ConElDiaDeMadrid()
    {
        var actual = Candidatura();
        var frontend = Otra(20, "Frontend Angular");
        var deOtraEmpresa = Candidatura(id: 21, empresa: new Empresa { Id = 4, Nombre = "Otra" });
        // 23:30 UTC del 2 de diciembre son las 00:30 del 3 en Madrid.
        var envios = new[]
        {
            Envio(1, EstadoEnvio.Enviada, 20, cuando: Ahora.AddDays(-10)),
            Envio(2, EstadoEnvio.SinConfirmar, 20, cuando: new DateTime(2026, 12, 2, 23, 30, 0, DateTimeKind.Utc)),
            Envio(3, EstadoEnvio.Enviada, 21, cuando: Ahora.AddHours(-1)),
            Envio(4, EstadoEnvio.Enviada, 12, cuando: Ahora.AddHours(-1)),
            Envio(5, EstadoEnvio.Fallido, 20, cuando: Ahora.AddHours(-1)),
            Envio(6, EstadoEnvio.EsperaTuOk, 20, cuando: Ahora.AddHours(-1)),
            Envio(7, EstadoEnvio.Enviada, 99, cuando: Ahora.AddHours(-1))
        };

        Assert.Equal("El 03/12/2026 ya enviaste una candidatura a Inditec («Frontend Angular»): mira que no sea la misma oferta.",
            ReglasEnvio.AvisoMismaEmpresa(actual, [actual, frontend, deOtraEmpresa], envios, Ahora));
    }

    [Fact]
    public void AvisoMismaEmpresa_CuentaLasEnviadasAMano_SinNingunEnvio()
    {
        var actual = Candidatura();
        var vieja = Otra(20, "Frontend Angular", enviadaEn: Ahora.AddDays(-20));
        var reciente = Otra(22, "Fullstack", enviadaEn: Ahora.AddDays(-2));
        reciente.CambiarEstado(EstadoCandidatura.Entrevista, Ahora.AddDays(-1), Origen.Manual);
        var sinEnviar = Otra(23, "QA");

        Assert.Equal("El 02/12/2026 ya enviaste una candidatura a Inditec («Fullstack»): mira que no sea la misma oferta.",
            ReglasEnvio.AvisoMismaEmpresa(actual, [actual, vieja, reciente, sinEnviar], [], Ahora));
        // La más reciente gana, venga de un envío o de la candidatura.
        Assert.Equal("El 03/12/2026 ya enviaste una candidatura a Inditec («Frontend Angular»): mira que no sea la misma oferta.",
            ReglasEnvio.AvisoMismaEmpresa(actual, [vieja, reciente], [Envio(1, EstadoEnvio.Enviada, 20, cuando: Ahora.AddDays(-1))], Ahora));
    }

    [Fact]
    public void AvisoMismaEmpresa_Hace30DiasOMasNoAvisa_YHaceCasi30Si()
    {
        var actual = Candidatura();
        var otra = Otra(20, "Backend .NET");

        Assert.Null(ReglasEnvio.AvisoMismaEmpresa(actual, [otra], [Envio(1, EstadoEnvio.Enviada, 20, cuando: Ahora.AddDays(-30))], Ahora));
        Assert.Null(ReglasEnvio.AvisoMismaEmpresa(actual, [Otra(21, "X", enviadaEn: Ahora.AddDays(-30))], [], Ahora));
        Assert.Null(ReglasEnvio.AvisoMismaEmpresa(actual, [actual, otra], [], Ahora));
        Assert.Equal("El 04/11/2026 ya enviaste una candidatura a Inditec («Backend .NET»): mira que no sea la misma oferta.",
            ReglasEnvio.AvisoMismaEmpresa(actual, [otra], [Envio(1, EstadoEnvio.Enviada, 20, cuando: Ahora.AddDays(-30).AddMinutes(1))], Ahora));
        Assert.Equal("El 04/11/2026 ya enviaste una candidatura a Inditec («X»): mira que no sea la misma oferta.",
            ReglasEnvio.AvisoMismaEmpresa(actual, [Otra(21, "X", enviadaEn: Ahora.AddDays(-30).AddMinutes(1))], [], Ahora));
    }

    [Fact]
    public void UltimaAMismaEmpresa_DaLaCandidaturaYLaHoraEnUtc_ONullSinNinguna()
    {
        var actual = Candidatura();
        var otra = Otra(20, "Frontend Angular");
        var cuando = new DateTime(2026, 12, 2, 23, 30, 0, DateTimeKind.Utc);

        var ultima = ReglasEnvio.UltimaAMismaEmpresa(actual, [actual, otra], [Envio(1, EstadoEnvio.Enviada, 20, cuando: cuando)], Ahora);

        Assert.NotNull(ultima);
        Assert.Same(otra, ultima.Value.Candidatura);
        Assert.Equal(cuando, ultima.Value.Fecha);
        Assert.Null(ReglasEnvio.UltimaAMismaEmpresa(actual, [actual, otra], [], Ahora));
    }

    [Theory]
    [InlineData(EstadoEnvio.EsperaTuOk, ReglasEnvio.MensajeBorradorSinEnviar)]
    [InlineData(EstadoEnvio.Enviando, ReglasEnvio.MensajeCorreoSinConfirmar)]
    [InlineData(EstadoEnvio.SinConfirmar, ReglasEnvio.MensajeCorreoSinConfirmar)]
    public void ComprobarPasoAEnviada_ConElCorreoAMedias_Da409CorreoEnMarchaConSuMensaje(EstadoEnvio estado, string mensaje)
    {
        var error = Assert.Throws<ReglaNegocioException>(() =>
            ReglasEnvio.ComprobarPasoAEnviada(EstadoCandidatura.Enviada, [EstadoEnvio.Cancelada, estado]));

        Assert.Equal((CodigosEnvio.CorreoEnMarcha, mensaje), (error.Codigo, error.Message));
        Assert.Null(error.Extensiones);
    }

    [Theory]
    [InlineData(EstadoEnvio.Enviada)]
    [InlineData(EstadoEnvio.Cancelada)]
    [InlineData(EstadoEnvio.Fallido)]
    public void ComprobarPasoAEnviada_ConElCorreoAcabadoOSinCorreo_Deja(EstadoEnvio estado)
    {
        ReglasEnvio.ComprobarPasoAEnviada(EstadoCandidatura.Enviada, [estado]);
        ReglasEnvio.ComprobarPasoAEnviada(EstadoCandidatura.Enviada, []);
    }

    [Theory]
    [InlineData(EstadoCandidatura.Descartada)]
    [InlineData(EstadoCandidatura.Entrevista)]
    [InlineData(EstadoCandidatura.Detectada)]
    public void ComprobarPasoAEnviada_AOtroEstado_DejaAunqueHayaUnBorradorOUnoSinConfirmar(EstadoCandidatura nuevo) =>
        ReglasEnvio.ComprobarPasoAEnviada(nuevo, [EstadoEnvio.EsperaTuOk, EstadoEnvio.SinConfirmar]);

    private static Envio PorPortal(int id, int candidaturaId = 12)
    {
        var e = RadarEmpleo.Domain.Envio.NuevoPorPortal(candidaturaId, 1, CanalEnvio.LinkedIn,
            "https://www.linkedin.com/jobs/view/1000000001", [Cv], Ahora.AddDays(-1));
        e.Id = id;
        return e;
    }

    [Fact]
    public void Comprobar_ConUnaSolicitudPorElPortalPendienteOEnviada_Da409EnvioActivoConSuTexto()
    {
        var pendiente = PorPortal(9);
        var enviada = PorPortal(10, candidaturaId: 13);
        enviada.YaLaHeEnviado(null, Ahora);

        foreach (var (candidatura, envio) in new[] { (Candidatura(), pendiente), (Candidatura(id: 13), enviada) })
        {
            var error = Assert.Throws<ReglaNegocioException>(() =>
                ReglasEnvio.Comprobar(candidatura, [Preparacion(1, lista: Ahora, candidaturaId: candidatura.Id)], [Envio(8, EstadoEnvio.Cancelada), envio]));

            Assert.Equal(("Esta candidatura ya tiene una solicitud por el portal pendiente o enviada.", CodigosEnvio.Activo),
                (error.Message, error.Codigo));
            Assert.Equal(new Dictionary<string, object?> { ["envioActivoId"] = envio.Id }, error.Extensiones);
        }
    }

    [Fact]
    public void Comprobar_ConLaSolicitudPorElPortalDescartada_DejaPrepararOtro()
    {
        var descartada = PorPortal(9);
        descartada.Cancelar(Ahora);
        var lista = Preparacion(1, lista: Ahora);

        Assert.Same(lista, ReglasEnvio.Comprobar(Candidatura(), [lista], [descartada]));
    }

    [Theory]
    [InlineData(EstadoEnvio.Comprobando)]
    [InlineData(EstadoEnvio.Rellenando)]
    [InlineData(EstadoEnvio.NecesitaTuAyuda)]
    public void ComprobarPasoAEnviada_ConElAgenteEnElPortal_Da409PortalEnMarcha(EstadoEnvio estado)
    {
        var error = Assert.Throws<ReglaNegocioException>(() =>
            ReglasEnvio.ComprobarPasoAEnviada(EstadoCandidatura.Enviada, [EstadoEnvio.Cancelada, estado]));

        Assert.Equal((CodigosEnvio.PortalEnMarcha,
                "Hay una solicitud por el portal a medias para esta candidatura: termínala o descártala en la ficha."),
            (error.Codigo, error.Message));
        Assert.Null(error.Extensiones);
        ReglasEnvio.ComprobarPasoAEnviada(EstadoCandidatura.Descartada, [estado]);
    }

    [Fact]
    public void ComprobarPasoAEnviada_ConUnaSolicitudQueTerminasTu_Deja()
    {
        // D7 de la F10: la envía Eduardo, así que pasarla a Enviada a mano es decir «Ya la he enviado» (lo cierra el servicio).
        ReglasEnvio.ComprobarPasoAEnviada(EstadoCandidatura.Enviada, [EstadoEnvio.LoTerminasTu]);
    }

    [Theory]
    [InlineData(null, CanalEnvio.Correo)]
    [InlineData(CanalEnvio.Correo, CanalEnvio.Correo)]
    [InlineData(CanalEnvio.LinkedIn, CanalEnvio.LinkedIn)]
    [InlineData(CanalEnvio.InfoJobs, CanalEnvio.InfoJobs)]
    [InlineData(CanalEnvio.WebEmpresa, CanalEnvio.WebEmpresa)]
    [InlineData((CanalEnvio)99, CanalEnvio.Correo)]
    public void CanalDe_ElPrevistoSiEsValido_YSiNoElCorreo_AunqueElEnlaceSeaDeLinkedIn(CanalEnvio? previsto, CanalEnvio esperado)
    {
        var preparacion = Preparacion(1, lista: Ahora);
        preparacion.CanalPrevisto = previsto;

        Assert.Equal(esperado, ReglasEnvio.CanalDe(preparacion));
    }

    [Theory]
    [InlineData("https://www.linkedin.com/jobs/view/1000000001", CanalEnvio.LinkedIn)]
    [InlineData("es.linkedin.com/jobs/view/1000000001", CanalEnvio.LinkedIn)]
    [InlineData("http://www.infojobs.net/madrid/dev/of-i1234567890", CanalEnvio.InfoJobs)]
    [InlineData("https://boards.greenhouse.io/inditec/jobs/123456", CanalEnvio.WebEmpresa)]
    [InlineData("https://empleo.inditec.example/ofertas/1", CanalEnvio.Correo)]
    [InlineData("https://notlinkedin.com/jobs/view/1", CanalEnvio.Correo)]
    [InlineData("https://linkedin.com.inditec.example/jobs/view/1", CanalEnvio.Correo)]
    [InlineData(null, CanalEnvio.Correo)]
    [InlineData("mailto:rrhh@inditec.example", CanalEnvio.Correo)]
    public void CanalSugerido_ElDelEnlace_YSiNoElCorreo(string? enlace, CanalEnvio esperado)
    {
        var candidatura = Candidatura();
        candidatura.Enlace = enlace;

        Assert.Equal(esperado, ReglasEnvio.CanalSugerido(candidatura));
    }
}
