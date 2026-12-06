using RadarEmpleo.Domain;
using Decision = RadarEmpleo.Domain.DecisionAutomatica;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las salvaguardas del envío automático (<see cref="ReglasEnvioAutomatico"/>, F11): cada regla del apartado 3.2 del plan
/// pasa con el caso bueno y falla con el malo, el horario de Madrid con los cambios de hora, y el desbloqueo.
/// </summary>
public class ReglasEnvioAutomaticoTests
{
    /// <summary>Martes 08/12/2026, 11:00 de Madrid (invierno, UTC+1).</summary>
    private static readonly DateTime Ahora = Utc(2026, 12, 8, 10, 0);
    private const string Cuenta = "ana@hotmail.example", Destino = "rrhh@empresa-prueba.example";
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static DateTime Utc(int a, int m, int d, int h, int min) => new(a, m, d, h, min, 0, DateTimeKind.Utc);

    private static AjustesEnvio Ajustes(bool activo = true, bool primero = true, int limite = 3, string? pausa = null)
    {
        var a = new AjustesEnvio();
        if (!activo) return a;
        a.Activar(Ahora.AddDays(-3));
        if (primero) a.ConfirmarPrimero();
        if (limite != a.LimiteDiario) a.CambiarLimite(limite);
        if (pausa is not null) a.Pausar(pausa, Ahora.AddHours(-1));
        return a;
    }

    /// <summary>Unos ajustes activos con un límite que no ha pasado por <see cref="AjustesEnvio.CambiarLimite"/> (como desde la BD).</summary>
    private static AjustesEnvio ConLimiteGuardado(int limite)
    {
        var a = Ajustes();
        typeof(AjustesEnvio).GetProperty(nameof(AjustesEnvio.LimiteDiario))!.SetValue(a, limite);
        return a;
    }

    /// <summary>Uno que pasa todas las reglas y sale ya: lleva una hora Lista y no hay ningún automático antes.</summary>
    private static ContextoAutomatico Bueno(DateTime? ahora = null) => new()
    {
        AhoraUtc = ahora ?? Ahora,
        PermitidoEnConfiguracion = true,
        EsDemo = false,
        Ajustes = Ajustes(),
        SoloACuentaConectada = false,
        CuentaConectada = Cuenta,
        TokenValido = true,
        EnviosManualesHechos = 5,
        EnviarSola = true,
        Canal = CanalEnvio.Correo,
        EstadoCandidatura = EstadoCandidatura.Preparada,
        Encaje = Encaje.Alto,
        EstadoPreparacion = EstadoPreparacion.Lista,
        Veredicto = VeredictoRevision.Lista,
        AceptadaPorEduardo = false,
        FallosDeReglas = false,
        AvisosRevisarAMano = 0,
        DudasDelRedactor = 0,
        ListaDesde = (ahora ?? Ahora).AddHours(-1),
        ConCarta = true,
        HayCv = true,
        HayCarta = true,
        AdjuntosIntactos = true,
        Destino = Destino,
        MismaOfertaYaEnviada = false,
        UltimoEnvioMismaEmpresa = null,
        EsBorradorExistente = true,
        HashProgramado = Hash,
        HashActual = Hash,
        EsperandoDesde = (ahora ?? Ahora).AddMinutes(-50),
        Gasto = new GastoDelDia(new DateOnly(2026, 12, 8), 2m, 0.5m, 3),
        TopeGastoDiario = 15m,
        AutomaticosEnviados = []
    };

    private static Decision.AManual AManual(ContextoAutomatico c) => Assert.IsType<Decision.AManual>(ReglasEnvioAutomatico.Evaluar(c));

    private static Decision.Programar Programada(ContextoAutomatico c) =>
        Assert.IsType<Decision.Programar>(ReglasEnvioAutomatico.Evaluar(c));

    [Fact]
    public void TodoBien_SaleYa()
    {
        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno()));
    }

    [Fact]
    public void SinEnviarSola_NoSeCreaNada_AunqueFallenOtras()
    {
        Assert.IsType<Decision.NoPedida>(ReglasEnvioAutomatico.Evaluar(Bueno() with { EnviarSola = false, EsDemo = true }));
    }

    /// <summary>Cada regla fija, rota sola sobre el caso bueno: pasa a manual con ese motivo y ningún otro.</summary>
    public static TheoryData<string> CasosFijos() => new(Fijos.Keys);

    private static readonly Dictionary<string, (Func<ContextoAutomatico, ContextoAutomatico> Romper, string Motivo)> Fijos = new()
    {
        ["no permitido en la configuración"] = (c => c with { PermitidoEnConfiguracion = false }, ReglasEnvioAutomatico.MotivoNoPermitido),
        ["demo"] = (c => c with { EsDemo = true }, "El envío automático está apagado en esta instalación."),
        ["sin activar en Ajustes"] = (c => c with { Ajustes = Ajustes(activo: false) }, "El envío automático no está activado en Ajustes."),
        ["modo prueba"] = (c => c with { SoloACuentaConectada = true },
            "El correo está en modo prueba: solo puede enviarse a tu propia cuenta."),
        ["sin cuenta conectada"] = (c => c with { CuentaConectada = null, TokenValido = false }, "Conecta el correo en Ajustes."),
        ["4 manuales"] = (c => c with { EnviosManualesHechos = 4 }, "Falta 1 envío manual para desbloquearlo."),
        ["ningún manual"] = (c => c with { EnviosManualesHechos = 0 }, "Faltan 5 envíos manuales para desbloquearlo."),
        ["LinkedIn"] = (c => c with { Canal = CanalEnvio.LinkedIn }, "Solo se envía sola por correo."),
        ["InfoJobs"] = (c => c with { Canal = CanalEnvio.InfoJobs }, ReglasEnvioAutomatico.MotivoNoEsCorreo),
        ["web de la empresa"] = (c => c with { Canal = CanalEnvio.WebEmpresa }, ReglasEnvioAutomatico.MotivoNoEsCorreo),
        ["candidatura enviada"] = (c => c with { EstadoCandidatura = EstadoCandidatura.Enviada }, "La candidatura ya no está como Preparada."),
        ["candidatura descartada"] = (c => c with { EstadoCandidatura = EstadoCandidatura.Descartada }, ReglasEnvioAutomatico.MotivoNoPreparada),
        ["encaje tiro largo"] = (c => c with { Encaje = Encaje.TiroLargo }, "Solo se envía sola con encaje alto o medio."),
        ["encaje no"] = (c => c with { Encaje = Encaje.No }, ReglasEnvioAutomatico.MotivoEncaje),
        ["encaje sin valorar"] = (c => c with { Encaje = Encaje.SinValorar }, ReglasEnvioAutomatico.MotivoEncaje),
        ["preparación con fallos"] = (c => c with { EstadoPreparacion = EstadoPreparacion.ConFallos }, "La preparación no está lista."),
        ["veredicto corregir"] = (c => c with { Veredicto = VeredictoRevision.Corregir }, "La última revisión no dio el visto bueno."),
        ["sin veredicto"] = (c => c with { Veredicto = null }, ReglasEnvioAutomatico.MotivoVeredicto),
        ["usarla igualmente"] = (c => c with { AceptadaPorEduardo = true }, "La aceptaste con fallos («Usarla igualmente»)."),
        ["fallos de reglas"] = (c => c with { FallosDeReglas = true }, "El CV no cumple las reglas de la app."),
        ["revisar a mano"] = (c => c with { AvisosRevisarAMano = 1 }, "El revisor pide revisar algo a mano."),
        ["dudas del redactor"] = (c => c with { DudasDelRedactor = 2 }, "Quedan dudas del redactor para ti."),
        ["sin CV"] = (c => c with { HayCv = false }, "Falta el CV en PDF."),
        ["con carta y sin su PDF"] = (c => c with { HayCarta = false }, "Falta la carta en PDF."),
        ["PDF cambiados"] = (c => c with { AdjuntosIntactos = false }, "Los PDF han cambiado desde la revisión."),
        ["sin destino"] = (c => c with { Destino = null }, "No escribiste la dirección al preparar."),
        ["destino en blanco"] = (c => c with { Destino = "  " }, ReglasEnvioAutomatico.MotivoSinDestino),
        ["destino no válido"] = (c => c with { Destino = "rrhh-empresa-prueba.example" }, "La dirección no es válida."),
        ["dos destinos"] = (c => c with { Destino = "a@empresa-prueba.example, b@empresa-prueba.example" },
            ReglasEnvioAutomatico.MotivoDestinoNoValido),
        ["destino con nombre"] = (c => c with { Destino = "RRHH <rrhh@empresa-prueba.example>" }, ReglasEnvioAutomatico.MotivoDestinoNoValido),
        ["destino a la propia cuenta"] = (c => c with { Destino = " Ana@Hotmail.example " }, "La dirección es la de tu propia cuenta."),
        ["misma oferta ya enviada"] = (c => c with { MismaOfertaYaEnviada = true }, "Esta oferta ya se envió desde otra candidatura."),
        ["misma empresa hace 29 días"] = (c => c with { UltimoEnvioMismaEmpresa = Utc(2026, 11, 9, 9, 0) },
            "El 09/11/2026 ya salió una candidatura a esta empresa: hace menos de 30 días."),
        ["misma empresa casi 30 días"] = (c => c with { UltimoEnvioMismaEmpresa = Ahora.AddDays(-30).AddMinutes(1) },
            "El 08/11/2026 ya salió una candidatura a esta empresa: hace menos de 30 días."),
        ["borrador cambiado"] = (c => c with { HashActual = new string('f', 64) }, "Lo has cambiado tú."),
        ["borrador sin hash al volver a mirarlo"] = (c => c with { HashActual = null }, ReglasEnvioAutomatico.MotivoCambiado),
        ["borrador sin el hash guardado"] = (c => c with { HashProgramado = null }, ReglasEnvioAutomatico.MotivoCambiado),
        ["borrador sin ningún hash"] = (c => c with { HashProgramado = null, HashActual = null }, ReglasEnvioAutomatico.MotivoCambiado),
        ["borrador sin fecha de alta"] = (c => c with { EsperandoDesde = null }, ReglasEnvioAutomatico.MotivoMuchaEspera),
        ["misma empresa en el futuro"] = (c => c with { UltimoEnvioMismaEmpresa = Utc(2026, 12, 9, 9, 0) },
            "El 09/12/2026 ya salió una candidatura a esta empresa: hace menos de 30 días."),
        ["límite diario 0"] = (c => c with { Ajustes = ConLimiteGuardado(0) }, "El límite diario de Ajustes no es válido."),
        ["límite diario 6"] = (c => c with { Ajustes = ConLimiteGuardado(6) }, ReglasEnvioAutomatico.MotivoLimiteNoValido),
        ["más de un día esperando"] = (c => c with { EsperandoDesde = Ahora.AddHours(-24).AddMinutes(-1) }, "Llevaba más de un día esperando."),
    };

    [Theory]
    [MemberData(nameof(CasosFijos))]
    public void ReglaFija_Rota_PasaAManualConSuMotivo(string caso)
    {
        var (romper, motivo) = Fijos[caso];

        var decision = AManual(romper(Bueno()));

        Assert.Equal([motivo], decision.Motivos);
        Assert.Equal(motivo, decision.Texto);
    }

    [Fact]
    public void VariasReglasRotas_DaTodosLosMotivosEnOrden()
    {
        var c = Bueno() with
        {
            SoloACuentaConectada = true,
            EnviosManualesHechos = 2,
            Encaje = Encaje.TiroLargo,
            DudasDelRedactor = 1,
            Destino = Cuenta
        };

        var decision = AManual(c);

        Assert.Equal(
        [
            "El correo está en modo prueba: solo puede enviarse a tu propia cuenta.",
            "Faltan 3 envíos manuales para desbloquearlo.",
            "Solo se envía sola con encaje alto o medio.",
            "Quedan dudas del redactor para ti.",
            "La dirección es la de tu propia cuenta."
        ], decision.Motivos);
        Assert.Equal("El correo está en modo prueba: solo puede enviarse a tu propia cuenta. Faltan 3 envíos manuales para "
                     + "desbloquearlo. Solo se envía sola con encaje alto o medio. Quedan dudas del redactor para ti. La dirección es "
                     + "la de tu propia cuenta.", decision.Texto);
    }

    [Fact]
    public void LosCasosBuenosDeCadaRegla_SalenYa()
    {
        var buenos = new[]
        {
            Bueno() with { Encaje = Encaje.Medio },
            Bueno() with { EnviosManualesHechos = 9 },
            Bueno() with { ConCarta = false, HayCarta = false },
            Bueno() with { Destino = " RRHH@Empresa-Prueba.example " },
            // Hace 30 días justos (o más) ya no cuenta.
            Bueno() with { UltimoEnvioMismaEmpresa = Ahora.AddDays(-30) },
            Bueno() with { UltimoEnvioMismaEmpresa = Ahora.AddDays(-45) },
            Bueno() with { HashActual = Hash.ToUpperInvariant() },
            // Al crearlo todavía no hay borrador: ni hashes ni fecha.
            Bueno() with { EsBorradorExistente = false, HashProgramado = null, HashActual = null, EsperandoDesde = null },
            Bueno() with { EsperandoDesde = Ahora.AddHours(-24) },
            Bueno() with { Gasto = new GastoDelDia(new DateOnly(2026, 12, 8), 14m, 0.99m, 9) },
        };

        Assert.All(buenos, c => Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(c)));
    }

    [Fact]
    public void ElPrimeroDeLaActivacion_EsperaTuOk()
    {
        Assert.IsType<Decision.PrimeraVez>(ReglasEnvioAutomatico.Evaluar(Bueno() with { Ajustes = Ajustes(primero: false) }));
    }

    [Fact]
    public void ElPrimero_ConUnaReglaRota_PasaAManualConElMotivo()
    {
        var decision = AManual(Bueno() with { Ajustes = Ajustes(primero: false), AvisosRevisarAMano = 2 });

        Assert.Equal([ReglasEnvioAutomatico.MotivoRevisarAMano], decision.Motivos);
    }

    [Fact]
    public void ElPrimero_EnPausaOFueraDeHorario_TambienEsperaTuOk()
    {
        var c = Bueno(Utc(2026, 12, 8, 22, 0)) with { Ajustes = Ajustes(primero: false, pausa: AjustesEnvio.MotivoPausaManual) };

        Assert.IsType<Decision.PrimeraVez>(ReglasEnvioAutomatico.Evaluar(c));
    }

    [Fact]
    public void EnPausa_NoSale_YConservaElMotivoDeLaPausa()
    {
        var decision = ReglasEnvioAutomatico.Evaluar(Bueno() with { Ajustes = Ajustes(pausa: AjustesEnvio.MotivoPausaSinConfirmar) });

        Assert.Equal(new Decision.Pausar("No se sabe si salió el último envío: dilo en su ficha.", Ahora), decision);
    }

    [Fact]
    public void EnPausa_ConUnaReglaRota_PasaAManual()
    {
        var decision = AManual(Bueno() with { Ajustes = Ajustes(pausa: AjustesEnvio.MotivoPausaManual), HayCv = false });

        Assert.Equal([ReglasEnvioAutomatico.MotivoSinCv], decision.Motivos);
    }

    [Fact]
    public void EnPausaFueraDeHorario_DiaLaHoraALaQueSaldria()
    {
        // 22:00 de Madrid: si se reanuda, saldría mañana a las 9:00 (08:00 UTC).
        var c = Bueno(Utc(2026, 12, 8, 21, 0)) with { Ajustes = Ajustes(pausa: AjustesEnvio.MotivoPausaManual) };

        Assert.Equal(new Decision.Pausar("Lo has pausado tú.", Utc(2026, 12, 9, 8, 0)), ReglasEnvioAutomatico.Evaluar(c));
    }

    [Fact]
    public void ConElTokenCaducado_Pausa()
    {
        Assert.Equal(new Decision.Pausar("Hay que volver a conectar el correo.", Ahora),
            ReglasEnvioAutomatico.Evaluar(Bueno() with { TokenValido = false }));
    }

    [Theory]
    [InlineData(15, 0)]
    [InlineData(14, 1)]
    [InlineData(20, 0)]
    public void EnElTopeDeGastoDeHoy_Pausa(int gastado, int reservado)
    {
        var c = Bueno() with { Gasto = new GastoDelDia(new DateOnly(2026, 12, 8), gastado, reservado, 9) };

        Assert.Equal(new Decision.Pausar("Se ha llegado al tope de gasto de hoy.", Ahora), ReglasEnvioAutomatico.Evaluar(c));
    }

    [Fact]
    public void RecienLista_EsperaLos15MinutosDeMargen()
    {
        var decision = Programada(Bueno() with { ListaDesde = Ahora.AddMinutes(-3) });

        Assert.Equal(new Decision.Programar(Ahora.AddMinutes(12), "Tienes 15 minutos para pararlo."), decision);
    }

    [Fact]
    public void Lista_Hace15MinutosJustos_SaleYa()
    {
        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno() with { ListaDesde = Ahora.AddMinutes(-15) }));
    }

    [Fact]
    public void ElAnteriorHaceMenosDe10Minutos_EsperaAQuePasen()
    {
        var decision = Programada(Bueno() with { AutomaticosEnviados = [Ahora.AddHours(-1), Ahora.AddMinutes(-4)] });

        Assert.Equal(new Decision.Programar(Ahora.AddMinutes(6), "Entre dos envíos automáticos pasan al menos 10 minutos."), decision);
    }

    [Fact]
    public void ElAnteriorHace10MinutosJustos_SaleYa()
    {
        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno() with { AutomaticosEnviados = [Ahora.AddMinutes(-10)] }));
    }

    [Fact]
    public void ConTresHoy_EsperaAMañanaALas9()
    {
        // 09:05, 09:30 y 10:15 de Madrid del 8; el de las 23:30 del 7 es de ayer.
        var enviados = new[] { Utc(2026, 12, 7, 22, 30), Utc(2026, 12, 8, 8, 5), Utc(2026, 12, 8, 8, 30), Utc(2026, 12, 8, 9, 15) };

        var decision = Programada(Bueno() with { AutomaticosEnviados = enviados });

        Assert.Equal(new Decision.Programar(Utc(2026, 12, 9, 8, 0), "Ya ha salido el límite de envíos automáticos del día."), decision);
    }

    [Fact]
    public void ConDosHoy_SaleYa_YElDeAntesDeLaMedianocheDeMadridEsDeAyer()
    {
        // 23:30 UTC del 7 son las 00:30 del 8 en Madrid: cuenta hoy. 22:59 UTC del 7 son las 23:59 del 7: ayer.
        var dosHoy = new[] { Utc(2026, 12, 7, 22, 59), Utc(2026, 12, 8, 8, 5), Utc(2026, 12, 8, 8, 30) };
        var tresHoy = new[] { Utc(2026, 12, 7, 23, 30), Utc(2026, 12, 8, 8, 5), Utc(2026, 12, 8, 8, 30) };

        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno() with { AutomaticosEnviados = dosHoy }));
        Assert.Equal(Utc(2026, 12, 9, 8, 0), Programada(Bueno() with { AutomaticosEnviados = tresHoy }).HoraUtc);
    }

    [Fact]
    public void ElLimiteDelDiaEsElDeLosAjustes()
    {
        var tres = new[] { Utc(2026, 12, 8, 8, 5), Utc(2026, 12, 8, 8, 30), Utc(2026, 12, 8, 9, 15) };

        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno() with { Ajustes = Ajustes(limite: 5), AutomaticosEnviados = tres }));
        Assert.Equal(Utc(2026, 12, 9, 8, 0),
            Programada(Bueno() with { Ajustes = Ajustes(limite: 1), AutomaticosEnviados = [Utc(2026, 12, 8, 8, 5)] }).HoraUtc);
    }

    [Theory]
    [InlineData(7, 59, false)] // 08:59 de Madrid
    [InlineData(8, 0, true)]   // 09:00
    [InlineData(19, 59, true)] // 20:59
    [InlineData(20, 0, false)] // 21:00: ya no
    public void Horario_De9A21DeMadrid(int horaUtc, int minuto, bool sale)
    {
        var c = Bueno(Utc(2026, 12, 8, horaUtc, minuto));

        var decision = ReglasEnvioAutomatico.Evaluar(c);

        if (sale) Assert.IsType<Decision.Enviar>(decision);
        else Assert.Equal("Solo sale sola de 9:00 a 21:00.", Assert.IsType<Decision.Programar>(decision).Motivo);
    }

    [Fact]
    public void AntesDeLas9_EsperaALas9DeHoy()
    {
        Assert.Equal(new Decision.Programar(Utc(2026, 12, 8, 8, 0), ReglasEnvioAutomatico.EsperaHorario),
            Programada(Bueno(Utc(2026, 12, 8, 5, 30))));
    }

    [Fact]
    public void DeNoche_EsperaALas9DeMañana()
    {
        // 23:30 de Madrid del 8.
        Assert.Equal(new Decision.Programar(Utc(2026, 12, 9, 8, 0), ReglasEnvioAutomatico.EsperaHorario),
            Programada(Bueno(Utc(2026, 12, 8, 22, 30))));
    }

    [Fact]
    public void ALas2055ConElAnteriorALas2050_EsperaAMañanaALas9()
    {
        // 20:55 de Madrid: los 10 minutos llevan a las 21:00, que ya está fuera del horario.
        var c = Bueno(Utc(2026, 12, 8, 19, 55)) with { AutomaticosEnviados = [Utc(2026, 12, 8, 19, 50)] };

        Assert.Equal(new Decision.Programar(Utc(2026, 12, 9, 8, 0), ReglasEnvioAutomatico.EsperaHorario), Programada(c));
    }

    [Fact]
    public void ElMargenQueAcabaDespuesDeLas21_EsperaAMañana()
    {
        // Lista a las 20:50 de Madrid: el margen acaba a las 21:05.
        var ahora = Utc(2026, 12, 8, 19, 50);

        Assert.Equal(Utc(2026, 12, 9, 8, 0), Programada(Bueno(ahora) with { ListaDesde = ahora }).HoraUtc);
    }

    [Fact]
    public void LimiteLlenoYDeNoche_EsperaSoloHastaMañana()
    {
        var tres = new[] { Utc(2026, 12, 8, 8, 5), Utc(2026, 12, 8, 8, 30), Utc(2026, 12, 8, 9, 15) };

        Assert.Equal(Utc(2026, 12, 9, 8, 0), Programada(Bueno(Utc(2026, 12, 8, 22, 0)) with { AutomaticosEnviados = tres }).HoraUtc);
    }

    [Fact]
    public void CambioDeHoraDeMarzo_LaNocheAntes_Las9DelDomingoSonLas7Utc()
    {
        // 28/03/2027: a las 02:00 el reloj salta a las 03:00 (de UTC+1 a UTC+2). El sábado a las 22:00 de Madrid son las 21:00 UTC.
        Assert.Equal(Utc(2027, 3, 28, 7, 0), Programada(Bueno(Utc(2027, 3, 27, 21, 0))).HoraUtc);
        // El domingo a las 03:30 de Madrid (01:30 UTC), lo mismo.
        Assert.Equal(Utc(2027, 3, 28, 7, 0), Programada(Bueno(Utc(2027, 3, 28, 1, 30))).HoraUtc);
        // Y a las 08:30 UTC ya son las 10:30: sale.
        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno(Utc(2027, 3, 28, 8, 30))));
    }

    [Fact]
    public void CambioDeHoraDeOctubre_LaNocheAntes_Las9DelDomingoSonLas8Utc()
    {
        // 25/10/2026: a las 03:00 el reloj vuelve a las 02:00 (de UTC+2 a UTC+1). El sábado a las 21:30 de Madrid son las 19:30 UTC.
        Assert.Equal(Utc(2026, 10, 25, 8, 0), Programada(Bueno(Utc(2026, 10, 24, 19, 30))).HoraUtc);
        // A las 07:30 UTC del domingo son las 08:30 de Madrid (el sábado a esa hora UTC ya serían las 09:30).
        Assert.Equal(Utc(2026, 10, 25, 8, 0), Programada(Bueno(Utc(2026, 10, 25, 7, 30))).HoraUtc);
        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno(Utc(2026, 10, 24, 7, 30))));
        // A las 20:00 UTC del domingo ya son las 21:00: fuera; a las 19:59, dentro.
        Assert.Equal(Utc(2026, 10, 26, 8, 0), Programada(Bueno(Utc(2026, 10, 25, 20, 0))).HoraUtc);
        Assert.IsType<Decision.Enviar>(ReglasEnvioAutomatico.Evaluar(Bueno(Utc(2026, 10, 25, 19, 59))));
    }

    [Fact]
    public void CambioDeHoraDeOctubre_ElLimiteCuentaLosDelDomingoDeMadrid()
    {
        // Sábado 24/10 lleno (en verano): espera al domingo a las 9:00 de invierno.
        var sabado = new[] { Utc(2026, 10, 24, 7, 5), Utc(2026, 10, 24, 7, 30), Utc(2026, 10, 24, 8, 0) };

        Assert.Equal(Utc(2026, 10, 25, 8, 0), Programada(Bueno(Utc(2026, 10, 24, 10, 0)) with { AutomaticosEnviados = sabado }).HoraUtc);
    }

    [Fact]
    public void EnviosParaDesbloqueo_SoloLosManualesPorCorreoEnviadosAOtraDireccion()
    {
        var envios = new[]
        {
            Envio("rrhh@uno.example"),
            Envio("rrhh@dos.example"),
            Envio("rrhh@tres.example", salioSegunEduardo: true),
            Envio("Ana@Hotmail.example"),                    // a la cuenta que lo mandó
            Envio("ana@outlook.example"),                   // a la cuenta conectada ahora
            Envio("rrhh@cuatro.example", enviada: false),   // borrador
            Envio("rrhh@cinco.example", automatico: true),
            Envio("rrhh@seis.example", sinConfirmar: true),
            RadarEmpleo.Domain.Envio.NuevoPorPortal(12, 34, CanalEnvio.LinkedIn, "https://www.linkedin.com/jobs/view/1",
                [new AdjuntoEnvio(7, "CV.pdf", 1000, Hash)], Ahora)
        };
        var portal = envios[^1];
        portal.YaLaHeEnviado(null, Ahora);
        Assert.Equal(EstadoEnvio.Enviada, portal.Estado);

        Assert.Equal(3, ReglasEnvioAutomatico.EnviosParaDesbloqueo(envios, "ana@outlook.example"));
        Assert.Equal(4, ReglasEnvioAutomatico.EnviosParaDesbloqueo(envios, null));
    }

    private static Envio Envio(string para, bool enviada = true, bool salioSegunEduardo = false, bool automatico = false,
        bool sinConfirmar = false)
    {
        var e = RadarEmpleo.Domain.Envio.Nuevo(12, 34, Cuenta, para, "Asunto", "Cuerpo", [new AdjuntoEnvio(7, "CV.pdf", 1000, Hash)], Ahora);
        if (automatico) typeof(RadarEmpleo.Domain.Envio).GetProperty(nameof(RadarEmpleo.Domain.Envio.Modo))!.SetValue(e, ModoEnvio.Automatico);
        if (!enviada) return e;
        e.EmpezarEnvio(Cuenta, Ahora);
        if (sinConfirmar || salioSegunEduardo) e.DejarSinConfirmar("Sin respuesta", Ahora);
        if (salioSegunEduardo) e.ConfirmarQueSalio(Ahora);
        else if (!sinConfirmar) e.MarcarEnviada(Ahora);
        return e;
    }
}
