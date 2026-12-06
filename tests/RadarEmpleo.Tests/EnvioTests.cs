using System.Text.Json;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>Máquina de estados de <see cref="Envio"/> (sin BD): cada operación solo vale desde sus estados.</summary>
public class EnvioTests
{
    private static readonly DateTime Ahora = new(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Luego = Ahora.AddMinutes(5);
    private static readonly AdjuntoEnvio Cv = new(7, "CV_Ana_NET.pdf", 120_000, new string('A', 64));
    private static readonly AdjuntoEnvio Carta = new(9, "Carta_Inditec.pdf", 50_000, new string('b', 64));
    private const string De = "ana@hotmail.example", Para = "rrhh@inditec.example", Asunto = "Candidatura: Dev – Ana", Cuerpo = "Hola:\nAdjunto mi CV.";

    private static Envio Nuevo(string? para = Para) => Envio.Nuevo(12, 34, De, para, Asunto, Cuerpo, [Carta, Cv], Ahora);

    /// <summary>
    /// Un envío llevado a <paramref name="estado"/>: por su camino los que usa la F9 y, los de la F10 (a los que todavía
    /// no lleva ningún método), poniéndolo a mano.
    /// </summary>
    private static Envio En(EstadoEnvio estado)
    {
        var e = Nuevo();
        e.Id = 5;
        switch (estado)
        {
            case EstadoEnvio.EsperaTuOk: break;
            case EstadoEnvio.Enviando: e.EmpezarEnvio("ana@hotmail.example", Ahora); break;
            case EstadoEnvio.Enviada: e.EmpezarEnvio("ana@hotmail.example", Ahora); e.MarcarEnviada(Ahora); break;
            case EstadoEnvio.SinConfirmar: e.EmpezarEnvio("ana@hotmail.example", Ahora); e.DejarSinConfirmar("Sin respuesta", Ahora); break;
            case EstadoEnvio.Cancelada: e.Cancelar(Ahora); break;
            case EstadoEnvio.Fallido:
                e.EmpezarEnvio("ana@hotmail.example", Ahora);
                e.DejarSinConfirmar("Sin respuesta", Ahora);
                e.ConfirmarQueNoSalio(Ahora);
                break;
            default: typeof(Envio).GetProperty(nameof(Envio.Estado))!.SetValue(e, estado); break;
        }
        Assert.Equal(estado, e.Estado);
        return e;
    }

    /// <summary>Cada operación, los estados desde los que vale, a cuál lleva y el error (mensaje y código) desde los demás.</summary>
    private static readonly Dictionary<string, (Action<Envio> Hacer, EstadoEnvio[] Desde, EstadoEnvio? A, string Mensaje, string Codigo)> Operaciones = new()
    {
        ["EditarCorreo"] = (e => e.EditarCorreo(De, "otra@inditec.example", "Otro", "Otro texto", [Cv]), [EstadoEnvio.EsperaTuOk], null,
            Envio.MensajeNoEditable, CodigosEnvio.NoEditable),
        ["EmpezarEnvio"] = (e => e.EmpezarEnvio("Ana@Hotmail.example", Luego), [EstadoEnvio.EsperaTuOk], EstadoEnvio.Enviando,
            Envio.MensajeNoConfirmable, CodigosEnvio.NoConfirmable),
        ["Cancelar"] = (e => e.Cancelar(Luego), [EstadoEnvio.EsperaTuOk, EstadoEnvio.LoTerminasTu], EstadoEnvio.Cancelada,
            Envio.MensajeNoEditable, CodigosEnvio.NoEditable),
        ["MarcarEnviada"] = (e => e.MarcarEnviada(Luego), [EstadoEnvio.Enviando], EstadoEnvio.Enviada, Envio.MensajeNoEnviando, CodigosEnvio.NoConfirmable),
        ["Rechazar"] = (e => e.Rechazar("Outlook no lo admite", Luego), [EstadoEnvio.Enviando], EstadoEnvio.EsperaTuOk,
            Envio.MensajeNoEnviando, CodigosEnvio.NoConfirmable),
        ["DejarSinConfirmar"] = (e => e.DejarSinConfirmar("Sin respuesta", Luego), [EstadoEnvio.Enviando], EstadoEnvio.SinConfirmar,
            Envio.MensajeNoEnviando, CodigosEnvio.NoConfirmable),
        ["ConfirmarQueSalio"] = (e => e.ConfirmarQueSalio(Luego), [EstadoEnvio.SinConfirmar], EstadoEnvio.Enviada,
            Envio.MensajeNoSinConfirmar, CodigosEnvio.NoConfirmable),
        ["ConfirmarQueNoSalio"] = (e => e.ConfirmarQueNoSalio(Luego), [EstadoEnvio.SinConfirmar], EstadoEnvio.Fallido,
            Envio.MensajeNoSinConfirmar, CodigosEnvio.NoConfirmable),
        ["YaLaHeEnviado"] = (e => e.YaLaHeEnviado(null, Luego), [EstadoEnvio.LoTerminasTu], EstadoEnvio.Enviada,
            Envio.MensajeNoPendientePortal, CodigosEnvio.NoConfirmable)
    };

    public static TheoryData<string, EstadoEnvio> TodasLasTransiciones()
    {
        var datos = new TheoryData<string, EstadoEnvio>();
        foreach (var nombre in Operaciones.Keys)
            foreach (var estado in Enum.GetValues<EstadoEnvio>())
                datos.Add(nombre, estado);
        return datos;
    }

    [Theory]
    [MemberData(nameof(TodasLasTransiciones))]
    public void CadaOperacion_SoloValeDesdeSuEstado_YSiNoValeNoCambiaNada(string operacion, EstadoEnvio desde)
    {
        var (hacer, valeDesde, a, mensaje, codigo) = Operaciones[operacion];
        var e = En(desde);
        var antes = JsonSerializer.Serialize(e);

        if (valeDesde.Contains(desde))
        {
            hacer(e);
            Assert.Equal(a ?? desde, e.Estado);
            Assert.Equal(a is null ? Ahora : Luego, e.FechaEstado);
            return;
        }

        var error = Assert.Throws<ReglaNegocioException>(() => hacer(e));
        Assert.Equal((mensaje, codigo), (error.Message, error.Codigo));
        Assert.Equal(antes, JsonSerializer.Serialize(e));
    }

    [Fact]
    public void Nuevo_EsUnBorradorDeCorreoManualEnEsperaTuOk_ConSuResumen()
    {
        var e = Envio.Nuevo(12, 34, " Ana@Hotmail.EXAMPLE ", "  RRHH@Inditec.example ", " " + Asunto + " ", "Hola:\r\nAdjunto mi CV.", [Carta, Cv], Ahora);

        Assert.Equal((12, 34, CanalEnvio.Correo, ModoEnvio.Manual, EstadoEnvio.EsperaTuOk), (e.CandidaturaId, e.PreparacionId, e.Canal, e.Modo, e.Estado));
        Assert.Equal((Para, Asunto, Cuerpo), (e.Destino, e.Asunto, e.Cuerpo));
        Assert.Equal("""[{"documentoId":7,"nombre":"CV_Ana_NET.pdf","bytes":120000,"sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},{"documentoId":9,"nombre":"Carta_Inditec.pdf","bytes":50000,"sha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}]""",
            e.AdjuntosJson);
        Assert.Equal([Cv with { Sha256 = new string('a', 64) }, Carta], e.LeerAdjuntos());
        Assert.Equal(ResumenEnvio.Hash(De, Para, Asunto, Cuerpo, [Cv, Carta]), e.HashResumen);
        Assert.Equal(e.HashResumen, e.CalcularResumen([Carta, Cv]));
        Assert.Equal((Ahora, Ahora), (e.FechaAlta, e.FechaEstado));
        Assert.Equal(De, e.CuentaRemitente);
        Assert.Equal((null, null, null, null), (e.ConfirmadoEn, e.FechaEnvio, e.TextoConfirmacion, e.Error));
        Assert.True(e.Ocupa);
        Assert.Equal((true, true, true, false), (e.PuedeEditar, e.PuedeConfirmar, e.PuedeCancelar, e.PuedeMarcarEnviada));
    }

    [Fact]
    public void Nuevo_SinDestino_ValeComoBorrador_PeroNoSePuedeEmpezarAEnviar()
    {
        var e = Nuevo(para: null);
        Assert.Equal("", e.Destino);
        var antes = JsonSerializer.Serialize(e);

        var error = Assert.Throws<ValidacionException>(() => e.EmpezarEnvio("ana@hotmail.example", Luego));

        Assert.Equal((ValidacionCorreo.MensajeSinDestino, "para"), (error.Message, error.Campo));
        Assert.Equal(antes, JsonSerializer.Serialize(e));
    }

    [Fact]
    public void Nuevo_SinAdjuntos_Da409_YConMasDeDosEsUnFalloDeCodigo()
    {
        var sin = Assert.Throws<ReglaNegocioException>(() => Envio.Nuevo(12, 34, De, Para, Asunto, Cuerpo, [], Ahora));
        Assert.Equal(("No hay ningún PDF de la preparación que adjuntar.", CodigosEnvio.SinAdjuntos), (sin.Message, sin.Codigo));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Envio.Nuevo(12, 34, De, Para, Asunto, Cuerpo, [Cv, Carta, Cv with { DocumentoId = 11 }], Ahora));
    }

    [Theory]
    [InlineData("a@b.example; c@d.example", "Asunto", "Cuerpo", "para")]
    [InlineData(Para, "Uno\nBcc: x@y.example", "Cuerpo", "asunto")]
    [InlineData(Para, "Asunto", "", "cuerpo")]
    public void EditarCorreo_ConUnCampoMal_Da400ConSuCampo_YNoCambiaNada(string para, string asunto, string cuerpo, string campo)
    {
        // Rechazado antes: el error tampoco se borra si la edición no vale.
        var e = En(EstadoEnvio.Enviando);
        e.Rechazar("Outlook no lo admite", Luego);
        var antes = JsonSerializer.Serialize(e);

        var error = Assert.Throws<ValidacionException>(() => e.EditarCorreo(De, para, asunto, cuerpo, [Cv]));

        Assert.Equal(campo, error.Campo);
        Assert.Equal(antes, JsonSerializer.Serialize(e));
        Assert.Equal("Outlook no lo admite", e.Error);
    }

    [Fact]
    public void EditarCorreo_CambiaLosDatosYElResumen_SinTocarElEstadoNiSuFecha()
    {
        var e = Nuevo();
        var hashAntes = e.HashResumen;

        e.EditarCorreo("Otra@Hotmail.example", "Otra@Inditec.example", "Otro asunto", "Otro\r\ntexto", [Cv]);

        Assert.Equal(("otra@inditec.example", "Otro asunto", "Otro\ntexto"), (e.Destino, e.Asunto, e.Cuerpo));
        Assert.Equal([Cv with { Sha256 = new string('a', 64) }], e.LeerAdjuntos());
        Assert.NotEqual(hashAntes, e.HashResumen);
        Assert.Equal(ResumenEnvio.Hash("otra@hotmail.example", "otra@inditec.example", "Otro asunto", "Otro\ntexto", [Cv]), e.HashResumen);
        Assert.Equal((EstadoEnvio.EsperaTuOk, Ahora), (e.Estado, e.FechaEstado));
    }

    [Fact]
    public void EnvioQueSale_ApuntaLaCuentaCuandoSeConfirmoYCuandoSalio()
    {
        var e = Nuevo();

        e.EmpezarEnvio("  Ana@Hotmail.example ", Ahora.AddMinutes(1));
        Assert.Equal((EstadoEnvio.Enviando, "ana@hotmail.example", Ahora.AddMinutes(1)), (e.Estado, e.CuentaRemitente, e.ConfirmadoEn));
        Assert.Equal((false, false, false, false), (e.PuedeEditar, e.PuedeConfirmar, e.PuedeCancelar, e.PuedeMarcarEnviada));

        e.MarcarEnviada(Ahora.AddMinutes(2));
        Assert.Equal((EstadoEnvio.Enviada, Ahora.AddMinutes(2), "Outlook aceptó el correo.", null),
            (e.Estado, e.FechaEnvio, e.TextoConfirmacion, e.Error));
        Assert.True(e.Ocupa);
    }

    [Fact]
    public void Rechazado_VuelveAEsperarTuOkConElError_YSePuedeVolverAPulsar()
    {
        var e = Nuevo();
        e.EmpezarEnvio("ana@hotmail.example", Ahora);

        e.Rechazar(new string('x', 1500), Luego);

        Assert.Equal((EstadoEnvio.EsperaTuOk, Luego, new string('x', 1000)), (e.Estado, e.FechaEstado, e.Error));
        Assert.Equal((null, null, De), (e.ConfirmadoEn, e.FechaEnvio, e.CuentaRemitente));
        Assert.True(e.PuedeConfirmar);

        e.EmpezarEnvio("ana@hotmail.example", Luego.AddMinutes(1));
        Assert.Equal((EstadoEnvio.Enviando, null, Luego.AddMinutes(1)), (e.Estado, e.Error, e.ConfirmadoEn));
    }

    [Fact]
    public void SinConfirmar_YEduardoDiceQueSalio_QuedaEnviadaConLaHoraDelIntento()
    {
        var e = Nuevo();
        e.EmpezarEnvio("ana@hotmail.example", Ahora);
        e.DejarSinConfirmar(Envio.MensajeInterrumpido, Ahora.AddMinutes(1));
        Assert.Equal((EstadoEnvio.SinConfirmar, "La app se cerró mientras enviaba: mira en Enviados de Outlook si salió."), (e.Estado, e.Error));
        Assert.Equal((true, false, true), (e.Ocupa, e.PuedeConfirmar, e.PuedeMarcarEnviada));

        e.ConfirmarQueSalio(Luego);

        Assert.Equal((EstadoEnvio.Enviada, Ahora, "Has confirmado que salió.", null, Luego),
            (e.Estado, e.FechaEnvio, e.TextoConfirmacion, e.Error, e.FechaEstado));
    }

    [Fact]
    public void SinConfirmar_YEduardoDiceQueNoSalio_QuedaFallidoYDejaDeOcupar()
    {
        var e = En(EstadoEnvio.SinConfirmar);

        e.ConfirmarQueNoSalio(Luego);

        Assert.Equal((EstadoEnvio.Fallido, "No salió (lo has confirmado tú).", null), (e.Estado, e.Error, e.FechaEnvio));
        Assert.False(e.Ocupa);
    }

    [Fact]
    public void EsperanTuOk_SonLosQueEsperanAEduardo_YTodosOcupan()
    {
        Assert.Equal([EstadoEnvio.EsperaTuOk, EstadoEnvio.NecesitaTuAyuda, EstadoEnvio.LoTerminasTu, EstadoEnvio.SinConfirmar],
            Envio.EstadosQueEsperanTuOk);
        Assert.All(Envio.EstadosQueEsperanTuOk, estado => Assert.Contains(estado, Envio.EstadosQueOcupan));
    }

    [Fact]
    public void Ocupa_SoloLosEstadosDelIndice()
    {
        EstadoEnvio[] ocupan =
        [
            EstadoEnvio.Comprobando, EstadoEnvio.Rellenando, EstadoEnvio.EsperaTuOk, EstadoEnvio.Enviando, EstadoEnvio.Enviada,
            EstadoEnvio.NecesitaTuAyuda, EstadoEnvio.LoTerminasTu, EstadoEnvio.SinConfirmar
        ];
        Assert.Equal(ocupan, Enum.GetValues<EstadoEnvio>().Where(estado => En(estado).Ocupa));
        Assert.Equal(ocupan, Envio.EstadosQueOcupan);
        Assert.Equal(11, Enum.GetValues<EstadoEnvio>().Length);
    }

    [Theory]
    [InlineData(EstadoEnvio.EsperaTuOk, false)]
    [InlineData(EstadoEnvio.Enviando, true)]
    [InlineData(EstadoEnvio.Enviada, true)]
    [InlineData(EstadoEnvio.SinConfirmar, true)]
    [InlineData(EstadoEnvio.Cancelada, false)]
    [InlineData(EstadoEnvio.Fallido, false)]
    public void EsConfirmacionRepetida_SoloSiYaSalioOEstaSaliendoConElMismoResumen(EstadoEnvio estado, bool repetida)
    {
        var e = En(estado);

        Assert.Equal(repetida, e.EsConfirmacionRepetida(e.HashResumen));
        Assert.Equal(repetida, e.EsConfirmacionRepetida(e.HashResumen.ToUpperInvariant()));
        Assert.False(e.EsConfirmacionRepetida(new string('0', 64)));
        Assert.False(e.EsConfirmacionRepetida(null));
    }

    [Fact]
    public void FallosDeCodigo_SinCuentaSinErrorOSinMotivo_NoCambianNada()
    {
        var borrador = Nuevo();
        Assert.Throws<ArgumentException>(() => borrador.EmpezarEnvio(" ", Luego));
        Assert.Throws<ArgumentException>(() => borrador.EmpezarEnvio(new string('a', 245) + "@hotmail.example", Luego));
        Assert.Equal(EstadoEnvio.EsperaTuOk, borrador.Estado);

        var enviando = En(EstadoEnvio.Enviando);
        Assert.Throws<ArgumentException>(() => enviando.Rechazar(" ", Luego));
        Assert.Throws<ArgumentException>(() => enviando.DejarSinConfirmar("", Luego));
        Assert.Equal(EstadoEnvio.Enviando, enviando.Estado);

        Assert.Throws<ArgumentException>(() => Envio.Nuevo(12, 34, new string('a', 255), Para, Asunto, Cuerpo, [Cv], Ahora));
        Assert.Throws<ArgumentException>(() => Envio.Nuevo(12, 34, "ana" + (char)0x202E + "@hotmail.example", Para, Asunto, Cuerpo, [Cv], Ahora));
    }

    [Theory]
    [InlineData("otra@hotmail.example")]
    [InlineData("ana@hotmail.test")]
    public void EmpezarEnvio_ConOtraCuentaConectadaQueLaDeLaVistaPrevia_Da409CuentaCambiada_YNoCambiaNada(string conectada)
    {
        var e = Nuevo();
        var antes = JsonSerializer.Serialize(e);

        var error = Assert.Throws<ReglaNegocioException>(() => e.EmpezarEnvio(conectada, Luego));

        Assert.Equal(("La cuenta de correo conectada ya no es la de la vista previa: revísala otra vez antes de enviar.", "CuentaCambiada"),
            (error.Message, error.Codigo));
        Assert.Equal(antes, JsonSerializer.Serialize(e));
    }

    [Fact]
    public void VistaPreviaSinCuentaConectada_NoSePuedeEnviar_HastaEditarlaConLaCuenta()
    {
        var e = Envio.Nuevo(12, 34, null, Para, Asunto, Cuerpo, [Cv], Ahora);
        Assert.Equal("", e.CuentaRemitente);
        Assert.Equal(ResumenEnvio.Hash("", Para, Asunto, Cuerpo, [Cv]), e.HashResumen);
        Assert.Equal(e.HashResumen, e.CalcularResumen([Cv]));

        Assert.Equal(CodigosEnvio.CuentaCambiada, Assert.Throws<ReglaNegocioException>(() => e.EmpezarEnvio(De, Luego)).Codigo);

        e.EditarCorreo(De, Para, Asunto, Cuerpo, [Cv]);
        Assert.Equal(ResumenEnvio.Hash(De, Para, Asunto, Cuerpo, [Cv]), e.HashResumen);
        Assert.Equal(e.HashResumen, e.CalcularResumen([Cv]));
        e.EmpezarEnvio(De, Luego);
        Assert.Equal(EstadoEnvio.Enviando, e.Estado);
    }

    [Fact]
    public void EditarCorreo_TrasUnRechazo_BorraElError()
    {
        var e = En(EstadoEnvio.Enviando);
        e.Rechazar("Outlook no lo admite", Luego);
        Assert.Equal("Outlook no lo admite", e.Error);

        e.EditarCorreo(De, Para, "Otro asunto", Cuerpo, [Cv]);

        Assert.Null(e.Error);
    }
}
