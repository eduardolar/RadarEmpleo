using System.Text.Json;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// El envío por portal de la F10a (sin BD): nace en LoTerminasTu con el enlace y los PDF, Eduardo solicita él y dice «Ya la
/// he enviado» (con el texto del portal o sin él), o lo descarta. Datos inventados.
/// </summary>
public class EnvioPortalTests
{
    private static readonly DateTime Ahora = new(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Luego = Ahora.AddMinutes(20);
    private static readonly AdjuntoEnvio Cv = new(7, "CV_Ana_NET.pdf", 120_000, new string('A', 64));
    private static readonly AdjuntoEnvio Carta = new(9, "Carta_Inditec.pdf", 50_000, new string('b', 64));
    private const string Enlace = "https://www.linkedin.com/jobs/view/1000000001";

    private static Envio Nuevo(CanalEnvio canal = CanalEnvio.LinkedIn, string? enlace = Enlace) =>
        Envio.NuevoPorPortal(12, 34, canal, enlace, [Carta, Cv], Ahora);

    [Fact]
    public void NuevoPorPortal_QuedaEnLoTerminasTu_ConElEnlaceLosPdfYSuResumen()
    {
        var e = Envio.NuevoPorPortal(12, 34, CanalEnvio.InfoJobs, "  http://www.infojobs.net/madrid/dev/of-i1234567890 ", [Carta, Cv], Ahora);

        Assert.Equal((12, 34, CanalEnvio.InfoJobs, ModoEnvio.Manual, EstadoEnvio.LoTerminasTu),
            (e.CandidaturaId, e.PreparacionId, e.Canal, e.Modo, e.Estado));
        Assert.Equal("https://www.infojobs.net/madrid/dev/of-i1234567890", e.Destino);
        Assert.Equal(("", "", ""), (e.Asunto, e.Cuerpo, e.CuentaRemitente));
        Assert.Equal([Cv with { Sha256 = new string('a', 64) }, Carta], e.LeerAdjuntos());
        Assert.Equal(ResumenEnvio.HashPortal(CanalEnvio.InfoJobs, e.Destino, [Cv, Carta]), e.HashResumen);
        Assert.Equal(e.HashResumen, e.CalcularResumen([Carta, Cv]));
        Assert.Equal((Ahora, Ahora), (e.FechaAlta, e.FechaEstado));
        Assert.Equal((null, null, null, null), (e.ConfirmadoEn, e.FechaEnvio, e.TextoConfirmacion, e.Error));
        Assert.True(e.Ocupa);
        Assert.Equal((false, false, true, false, true),
            (e.PuedeEditar, e.PuedeConfirmar, e.PuedeCancelar, e.PuedeMarcarEnviada, e.PuedeDecirQueLaEnviaste));
    }

    [Fact]
    public void CalcularResumen_ConUnPdfCambiadoEnDisco_YaNoEsElGuardado()
    {
        var e = Nuevo();

        Assert.NotEqual(e.HashResumen, e.CalcularResumen([Cv with { Sha256 = new string('c', 64) }, Carta]));
        Assert.NotEqual(e.HashResumen, e.CalcularResumen([Cv]));
    }

    [Fact]
    public void NuevoPorPortal_PorCorreoOConUnCanalQueNoExiste_EsUnFalloDeCodigo()
    {
        Assert.Throws<ArgumentException>(() => Nuevo(CanalEnvio.Correo));
        Assert.Throws<ArgumentException>(() => Nuevo((CanalEnvio)99));
    }

    [Fact]
    public void NuevoPorPortal_SinAdjuntos_Da409_YConMasDeDosEsUnFalloDeCodigo()
    {
        var sin = Assert.Throws<ReglaNegocioException>(() => Envio.NuevoPorPortal(12, 34, CanalEnvio.LinkedIn, Enlace, [], Ahora));
        Assert.Equal(("No hay ningún PDF de la preparación que adjuntar.", CodigosEnvio.SinAdjuntos), (sin.Message, sin.Codigo));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Envio.NuevoPorPortal(12, 34, CanalEnvio.LinkedIn, Enlace, [Cv, Carta, Cv with { DocumentoId = 11 }], Ahora));
    }

    public static TheoryData<string?, string> EnlacesQueNoValen() => new()
    {
        { null, Envio.MensajeSinEnlace },
        { "   ", Envio.MensajeSinEnlace },
        { "mailto:rrhh@inditec.example", Envio.MensajeEnlaceNoValido },
        { "inditec", Envio.MensajeEnlaceNoValido },
        { "https://ana:clave@empleo.inditec.example/ofertas/1", Envio.MensajeEnlaceNoValido },
        { "https://empleo.inditec.example/ofertas/1 2", Envio.MensajeEnlaceNoValido },
        { "https://empleo.inditec.example/ofertas/" + (char)0x202E + "1", Envio.MensajeEnlaceNoValido },
        { "https://empleo.inditec.example/" + new string('a', 231), Envio.MensajeEnlaceLargo }
    };

    [Theory]
    [MemberData(nameof(EnlacesQueNoValen))]
    public void NuevoPorPortal_ConUnEnlaceQueNoVale_Da400EnElCampoEnlace(string? enlace, string mensaje)
    {
        var error = Assert.Throws<ValidacionException>(() => Nuevo(CanalEnvio.WebEmpresa, enlace));

        Assert.Equal((mensaje, "enlace"), (error.Message, error.Campo));
    }

    [Fact]
    public void NuevoPorPortal_ConUnEnlaceDe254Caracteres_Vale()
    {
        var enlace = "https://empleo.inditec.example/" + new string('a', 223);
        Assert.Equal(254, enlace.Length);

        Assert.Equal(enlace, Nuevo(CanalEnvio.WebEmpresa, enlace).Destino);
    }

    [Fact]
    public void NuevoPorPortal_ConUnEnlaceDeLinkedInLargo_GuardaElCortoConSuId()
    {
        var largo = "https://es.linkedin.com/jobs/view/backend-net-at-inditec-1000000001?trk=" + new string('x', 250);

        Assert.Equal("https://www.linkedin.com/jobs/view/1000000001", Nuevo(CanalEnvio.LinkedIn, largo).Destino);
        Assert.Equal(Enlace + "?trk=corto", Nuevo(CanalEnvio.LinkedIn, Enlace + "?trk=corto").Destino);
    }

    [Theory]
    [InlineData(CanalEnvio.LinkedIn, "La enviaste tú por LinkedIn.")]
    [InlineData(CanalEnvio.InfoJobs, "La enviaste tú por InfoJobs.")]
    [InlineData(CanalEnvio.WebEmpresa, "La enviaste tú por la web de la empresa.")]
    public void YaLaHeEnviado_SinTexto_QuedaEnviadaConQuienLaEnvio(CanalEnvio canal, string texto)
    {
        var e = Nuevo(canal, "https://empleo.inditec.example/ofertas/1");
        var hash = e.HashResumen;

        e.YaLaHeEnviado("  \r\n ", Luego);

        Assert.Equal((EstadoEnvio.Enviada, texto, (DateTime?)Luego, (DateTime?)Luego, Luego),
            (e.Estado, e.TextoConfirmacion, e.FechaEnvio, e.ConfirmadoEn, e.FechaEstado));
        Assert.Equal((hash, (string?)null), (e.HashResumen, e.Error));
        Assert.True(e.Ocupa);
        Assert.Equal((false, false), (e.PuedeCancelar, e.PuedeDecirQueLaEnviaste));
    }

    [Fact]
    public void YaLaHeEnviado_ConElTextoDelPortal_LoGuardaEnUnaLinea()
    {
        var e = Nuevo();

        e.YaLaHeEnviado("  Solicitud enviada\r\n\r\n a Inditec\t" + char.ConvertFromUtf32(0x1F389) + "  ", Luego);

        Assert.Equal("Solicitud enviada a Inditec " + char.ConvertFromUtf32(0x1F389), e.TextoConfirmacion);
    }

    [Fact]
    public void YaLaHeEnviado_Repetido_Da409_PeroEsUnaConfirmacionRepetidaConElMismoResumen()
    {
        var e = Nuevo();
        e.YaLaHeEnviado("Enviada", Luego);
        var antes = JsonSerializer.Serialize(e);

        var error = Assert.Throws<ReglaNegocioException>(() => e.YaLaHeEnviado("Otra vez", Luego.AddMinutes(1)));

        Assert.Equal(("Esta solicitud por el portal ya no está pendiente de que la envíes.", CodigosEnvio.NoConfirmable),
            (error.Message, error.Codigo));
        Assert.Equal(antes, JsonSerializer.Serialize(e));
        Assert.True(e.EsConfirmacionRepetida(e.HashResumen.ToUpperInvariant()));
        Assert.False(e.EsConfirmacionRepetida(e.CalcularResumen([Cv])));
    }

    public static TheoryData<string, string> TextosQueNoValen() => new()
    {
        { new string('a', 201), Envio.MensajeTextoConfirmacionLargo },
        { "Enviada" + (char)0x202E + "1", Envio.MensajeTextoConfirmacionNoValido },
        { "Enviada" + (char)0x200B, Envio.MensajeTextoConfirmacionNoValido },
        { "Enviada" + (char)7, Envio.MensajeTextoConfirmacionNoValido }
    };

    [Theory]
    [MemberData(nameof(TextosQueNoValen))]
    public void YaLaHeEnviado_ConUnTextoQueNoVale_Da400EnSuCampo_YNoCambiaNada(string texto, string mensaje)
    {
        var e = Nuevo();
        var antes = JsonSerializer.Serialize(e);

        var error = Assert.Throws<ValidacionException>(() => e.YaLaHeEnviado(texto, Luego));

        Assert.Equal((mensaje, "textoConfirmacion"), (error.Message, error.Campo));
        Assert.Equal(antes, JsonSerializer.Serialize(e));
    }

    [Fact]
    public void YaLaHeEnviado_ConUnTextoDe200Caracteres_Vale()
    {
        var e = Nuevo();

        e.YaLaHeEnviado(new string('a', 200), Luego);

        Assert.Equal(new string('a', 200), e.TextoConfirmacion);
    }

    [Fact]
    public void Cancelar_DesdeLoTerminasTu_LaDescartaYDejaDeOcupar_YYaEnviadaNoSePuedeDescartar()
    {
        var pendiente = Nuevo();
        pendiente.Cancelar(Luego);
        Assert.Equal((EstadoEnvio.Cancelada, Luego, false), (pendiente.Estado, pendiente.FechaEstado, pendiente.Ocupa));

        var enviada = Nuevo();
        enviada.YaLaHeEnviado(null, Luego);
        var antes = JsonSerializer.Serialize(enviada);
        var error = Assert.Throws<ReglaNegocioException>(() => enviada.Cancelar(Luego.AddMinutes(1)));

        Assert.Equal(("Esta solicitud por el portal ya no está pendiente: no se puede descartar.", CodigosEnvio.NoEditable),
            (error.Message, error.Codigo));
        Assert.Equal(antes, JsonSerializer.Serialize(enviada));
    }

    [Fact]
    public void LoDelCorreo_NoValeEnUnoPorPortal_YNoCambiaNada()
    {
        var e = Nuevo();
        var antes = JsonSerializer.Serialize(e);

        Assert.Equal(CodigosEnvio.NoEditable, Assert.Throws<ReglaNegocioException>(() =>
            e.EditarCorreo("ana@hotmail.example", "rrhh@inditec.example", "Asunto", "Cuerpo", [Cv])).Codigo);
        Assert.Equal(CodigosEnvio.NoEditable, Assert.Throws<ReglaNegocioException>(() => e.CambiarAdjuntos([Cv])).Codigo);
        Assert.Equal(CodigosEnvio.NoConfirmable, Assert.Throws<ReglaNegocioException>(() =>
            e.EmpezarEnvio("ana@hotmail.example", Luego)).Codigo);
        Assert.Equal(CodigosEnvio.NoConfirmable, Assert.Throws<ReglaNegocioException>(() => e.ConfirmarQueSalio(Luego)).Codigo);
        Assert.Equal(antes, JsonSerializer.Serialize(e));
    }
}
