using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>Máquina de estados de <see cref="Preparacion"/> (sin BD) y forma del JSON de <see cref="PreparacionDto"/>.</summary>
public class PreparacionTests
{
    private static readonly DateTime Ahora = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Luego = Ahora.AddMinutes(5);
    private const string Informe = """{"fallos":[{"documento":"CV"}]}""";

    private static Preparacion Nueva() =>
        Preparacion.Nueva(12, "CVs/CV_Ejemplo_Persona_NET.docx", "NET", true, "Semana 2026-11-30 (30 nov - 6 dic)", Ahora);

    /// <summary>Una preparación llevada a <paramref name="estado"/> por el camino más corto.</summary>
    private static Preparacion En(EstadoPreparacion estado)
    {
        var p = Nueva();
        if (estado == EstadoPreparacion.EnCola) return p;
        p.EmpezarRedaccion(Ahora);
        switch (estado)
        {
            case EstadoPreparacion.Redactando: break;
            case EstadoPreparacion.Revisando: p.PasarARevision(Ahora, null, null, null); break;
            case EstadoPreparacion.Corrigiendo: p.AnotarFallos(Ahora, Informe); break;
            case EstadoPreparacion.Lista: p.PasarARevision(Ahora, null, null, null); p.Aprobar(Ahora, null); break;
            case EstadoPreparacion.ConFallos:
                p.PasarARevision(Ahora, null, null, null);
                for (var i = 0; i < Preparacion.CorreccionesAutomaticas; i++)
                {
                    p.AnotarFallos(Ahora, Informe);
                    p.PasarARevision(Ahora, null, null, null);
                }
                p.AnotarFallos(Ahora, Informe);
                break;
            case EstadoPreparacion.Error: p.Fallar(Ahora, "Mal"); break;
            case EstadoPreparacion.Cancelada: p.Cancelar(Ahora); break;
        }
        Assert.Equal(estado, p.Estado);
        return p;
    }

    private static readonly EstadoPreparacion[] Activos =
        [EstadoPreparacion.EnCola, EstadoPreparacion.Redactando, EstadoPreparacion.Revisando, EstadoPreparacion.Corrigiendo];

    /// <summary>Cada operación con los estados desde los que vale; desde cualquier otro tiene que lanzar.</summary>
    private static readonly Dictionary<string, (Action<Preparacion> Hacer, EstadoPreparacion[] Desde)> Operaciones = new()
    {
        ["EmpezarRedaccion"] = (p => p.EmpezarRedaccion(Luego), [EstadoPreparacion.EnCola]),
        ["PasarARevision"] = (p => p.PasarARevision(Luego, "[]", "[]", "[]"), [EstadoPreparacion.Redactando, EstadoPreparacion.Corrigiendo]),
        ["Aprobar"] = (p => p.Aprobar(Luego, "{}"), [EstadoPreparacion.Revisando]),
        ["AnotarFallos"] = (p => p.AnotarFallos(Luego, Informe),
            [EstadoPreparacion.Redactando, EstadoPreparacion.Revisando, EstadoPreparacion.Corrigiendo]),
        ["UsarIgualmente"] = (p => p.UsarIgualmente(Luego), [EstadoPreparacion.ConFallos]),
        ["Reintentar"] = (p => p.Reintentar(Luego), [EstadoPreparacion.Error, EstadoPreparacion.ConFallos]),
        ["FallarAlPublicar"] = (p => p.FallarAlPublicar(Luego, "{}", "Mal"), [EstadoPreparacion.Revisando]),
        // Solo desde el Error de FallarAlPublicar, al que En() no llega.
        ["ReintentarPublicacion"] = (p => p.ReintentarPublicacion(Luego), []),
        ["VolverARevisar"] = (p => p.VolverARevisar(Luego), [EstadoPreparacion.Lista, EstadoPreparacion.ConFallos]),
        ["Fallar"] = (p => p.Fallar(Luego, "Mal"), Activos),
        ["Cancelar"] = (p => p.Cancelar(Luego), Activos)
    };

    public static TheoryData<string, EstadoPreparacion, bool> TodasLasTransiciones()
    {
        var datos = new TheoryData<string, EstadoPreparacion, bool>();
        foreach (var (nombre, operacion) in Operaciones)
            foreach (var estado in Enum.GetValues<EstadoPreparacion>())
                datos.Add(nombre, estado, operacion.Desde.Contains(estado));
        return datos;
    }

    [Theory]
    [MemberData(nameof(TodasLasTransiciones))]
    public void CadaOperacion_SoloValeDesdeSusEstados_YSiNoValeNoCambiaNada(string operacion, EstadoPreparacion desde, bool vale)
    {
        var p = En(desde);
        var antes = JsonSerializer.Serialize(p);

        if (vale)
        {
            Operaciones[operacion].Hacer(p);
            Assert.Equal(Luego, p.FechaEstado);
            return;
        }

        var error = Assert.Throws<ReglaNegocioException>(() => Operaciones[operacion].Hacer(p));
        Assert.Equal(operacion switch
        {
            "UsarIgualmente" => ("Solo se puede usar igualmente una preparación que ha quedado con fallos.", CodigosPreparacion.NoUsableIgualmente),
            "Reintentar" or "ReintentarPublicacion" =>
                ("Solo se puede reintentar una preparación que ha fallado o ha quedado con fallos.", CodigosPreparacion.NoReintentable),
            "VolverARevisar" =>
                ("Solo se puede volver a revisar una preparación lista o que ha quedado con fallos del revisor.", CodigosPreparacion.NoRevisable),
            _ when Activos.Contains(desde) => ("Esta preparación no está en el paso adecuado para eso.", CodigosPreparacion.Cambiada),
            _ => ("Esta preparación ya ha terminado.", (string?)CodigosPreparacion.NoActiva)
        }, (error.Message, error.Codigo));
        Assert.Equal(antes, JsonSerializer.Serialize(p));
    }

    [Fact]
    public void Nueva_QuedaEnColaSinPasoNiVuelta()
    {
        var p = Nueva();

        Assert.Equal(EstadoPreparacion.EnCola, p.Estado);
        Assert.Equal(12, p.CandidaturaId);
        Assert.Equal("CVs/CV_Ejemplo_Persona_NET.docx", p.CvPartidaRuta);
        Assert.Equal("NET", p.Stack);
        Assert.True(p.ConCarta);
        Assert.Equal("Semana 2026-11-30 (30 nov - 6 dic)", p.CarpetaSemana);
        Assert.Equal(0, p.Paso);
        Assert.Equal(0, p.Vuelta);
        Assert.Equal(2, p.VueltasMaximas);
        Assert.Equal(0m, p.CosteUsd);
        Assert.Equal(Ahora, p.FechaAlta);
        Assert.Equal(Ahora, p.FechaEstado);
        Assert.Null(p.Inicio);
        Assert.Null(p.Fin);
        Assert.Null(p.Veredicto);
        Assert.False(p.AceptadaPorEduardo);
        Assert.True(p.EsActiva);
        Assert.True(p.PuedeCancelar);
        Assert.False(p.PuedeReintentar);
        Assert.False(p.PuedeUsarIgualmente);
    }

    [Theory]
    [InlineData("", "NET", "Semana")]
    [InlineData("cv.docx", " ", "Semana")]
    [InlineData("cv.docx", "NET", "")]
    public void Nueva_SinRutaStackOCarpeta_Lanza(string ruta, string stack, string carpeta)
    {
        Assert.Throws<ArgumentException>(() => Preparacion.Nueva(12, ruta, stack, false, carpeta, Ahora));
    }

    [Fact]
    public void CaminoFeliz_RedactaRevisaYQuedaLista()
    {
        var p = Nueva();

        p.EmpezarRedaccion(Ahora.AddMinutes(1));
        Assert.Equal((EstadoPreparacion.Redactando, 1, 0), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal(Ahora.AddMinutes(1), p.Inicio);

        p.PasarARevision(Ahora.AddMinutes(2), """["c"]""", """["p"]""", """["d"]""");
        Assert.Equal((EstadoPreparacion.Revisando, 2, 0), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal(("""["c"]""", """["p"]""", """["d"]"""), (p.CambiosJson, p.PuentesJson, p.DudasJson));
        Assert.Null(p.Veredicto);

        p.Aprobar(Ahora.AddMinutes(3), """{"sugerencias":[]}""");
        Assert.Equal((EstadoPreparacion.Lista, 2, 0), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal(VeredictoRevision.Lista, p.Veredicto);
        Assert.Equal("""{"sugerencias":[]}""", p.InformeRevisorJson);
        Assert.False(p.AceptadaPorEduardo);
        Assert.Equal(Ahora.AddMinutes(1), p.Inicio);
        Assert.Equal(Ahora.AddMinutes(3), p.Fin);
        Assert.False(p.EsActiva);
        Assert.False(p.PuedeCancelar);
        Assert.False(p.PuedeReintentar);
    }

    [Fact]
    public void ConFallosDelRevisor_CorrigeDosVecesYALaTerceraQuedaConFallos()
    {
        var p = En(EstadoPreparacion.Revisando);

        Assert.Equal(EstadoPreparacion.Corrigiendo, p.AnotarFallos(Ahora, "uno"));
        Assert.Equal((EstadoPreparacion.Corrigiendo, 3, 1), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal(VeredictoRevision.Corregir, p.Veredicto);
        Assert.Equal("uno", p.InformeRevisorJson);
        Assert.True(p.QuedanCorrecciones);
        p.PasarARevision(Ahora, """["segunda"]""", null, null);
        Assert.Equal("""["segunda"]""", p.CambiosJson);

        Assert.Equal(EstadoPreparacion.Corrigiendo, p.AnotarFallos(Ahora, "dos"));
        Assert.Equal((EstadoPreparacion.Corrigiendo, 5, 2), (p.Estado, p.Paso, p.Vuelta));
        Assert.False(p.QuedanCorrecciones);
        p.PasarARevision(Ahora, null, null, null);

        Assert.Equal(EstadoPreparacion.ConFallos, p.AnotarFallos(Luego, "tres"));
        Assert.Equal((EstadoPreparacion.ConFallos, 6, 2), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal("tres", p.InformeRevisorJson);
        Assert.False(p.FallosDeReglas);
        Assert.Equal(Luego, p.Fin);
        Assert.False(p.EsActiva);
        Assert.True(p.PuedeReintentar);
        Assert.True(p.PuedeUsarIgualmente);
    }

    [Fact]
    public void CorrigeYElRevisorLaDaPorBuena_QuedaLista()
    {
        var p = En(EstadoPreparacion.Corrigiendo);
        p.PasarARevision(Ahora, null, null, null);

        p.Aprobar(Luego, null);

        Assert.Equal((EstadoPreparacion.Lista, 3, 1), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal(VeredictoRevision.Lista, p.Veredicto);
        Assert.Null(p.InformeRevisorJson);
    }

    [Theory]
    [InlineData(EstadoPreparacion.Redactando, true)]
    [InlineData(EstadoPreparacion.Revisando, false)]
    public void ConUnFalloQueNoSeCorrigeCambiandoTramos_QuedaConFallosSinGastarVuelta(EstadoPreparacion desde, bool deReglas)
    {
        var p = En(desde);
        var paso = p.Paso;

        Assert.Equal(EstadoPreparacion.ConFallos, p.AnotarFallos(Luego, "empresa en un tramo fijo", corregibles: false));

        Assert.Equal((paso, 0, deReglas, Luego, Luego), (p.Paso, p.Vuelta, p.FallosDeReglas, p.FechaEstado, p.Fin));
        Assert.Equal(("empresa en un tramo fijo", VeredictoRevision.Corregir), (p.InformeRevisorJson, p.Veredicto));
        Assert.True(p.PuedeReintentar);
    }

    [Fact]
    public void SiFallanLasReglasDeLaApp_CorrigeSinPasarPorElRevisorYTambienGastaVueltas()
    {
        var p = En(EstadoPreparacion.Redactando);

        Assert.Equal(EstadoPreparacion.Corrigiendo, p.AnotarFallos(Ahora, "2 páginas"));
        Assert.Equal(EstadoPreparacion.Corrigiendo, p.AnotarFallos(Ahora, "sigue en 2 páginas"));
        Assert.Equal((3, 2), (p.Paso, p.Vuelta));

        Assert.Equal(EstadoPreparacion.ConFallos, p.AnotarFallos(Ahora, "y sigue"));
        Assert.Equal((3, 2), (p.Paso, p.Vuelta));
        Assert.Equal(VeredictoRevision.Corregir, p.Veredicto);
        Assert.Equal("y sigue", p.InformeRevisorJson);
        Assert.True(p.FallosDeReglas);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UsarIgualmente_SiLaUltimaVueltaNoDejoDocumentosValidos_NoVale(bool unaVueltaAnteriorSiValia)
    {
        var p = En(EstadoPreparacion.Redactando);
        if (unaVueltaAnteriorSiValia)
        {
            // La primera redacción llegó al revisor; son las correcciones las que rompen las reglas.
            p.PasarARevision(Ahora, null, null, null);
            p.AnotarFallos(Ahora, "del revisor");
            Assert.False(p.FallosDeReglas);
        }
        while (p.AnotarFallos(Ahora, "2 páginas") != EstadoPreparacion.ConFallos) { }
        Assert.True(p.FallosDeReglas);
        Assert.False(p.PuedeUsarIgualmente);
        Assert.True(p.PuedeReintentar);

        var error = Assert.Throws<ReglaNegocioException>(() => p.UsarIgualmente(Luego));

        Assert.Equal(("La última corrección no dejó un CV válido: pulsa «Corregir otra vez».", CodigosPreparacion.FallosDeReglas),
            (error.Message, error.Codigo));
        Assert.Equal(EstadoPreparacion.ConFallos, p.Estado);
        Assert.False(p.AceptadaPorEduardo);

        // Si la corrección que pide Eduardo cumple las reglas y el revisor vuelve a poner pegas, ya sí hay qué usar.
        p.Reintentar(Luego);
        p.PasarARevision(Luego, null, null, null);
        Assert.Equal(EstadoPreparacion.ConFallos, p.AnotarFallos(Luego, "del revisor"));
        Assert.False(p.FallosDeReglas);
        Assert.True(p.PuedeUsarIgualmente);
        p.UsarIgualmente(Luego);
        Assert.Equal(EstadoPreparacion.Lista, p.Estado);
    }

    [Fact]
    public void Aprobar_TrasUnosFallosDeReglas_LosDaPorResueltos()
    {
        var p = En(EstadoPreparacion.Redactando);
        p.AnotarFallos(Ahora, "2 páginas");
        Assert.True(p.FallosDeReglas);
        p.PasarARevision(Ahora, null, null, null);

        p.Aprobar(Luego, null);

        Assert.False(p.FallosDeReglas);
        Assert.Equal(VeredictoRevision.Lista, p.Veredicto);
    }

    [Fact]
    public void UsarIgualmente_DejaListaYMarcadaSinCambiarElVeredicto()
    {
        var p = En(EstadoPreparacion.ConFallos);

        p.UsarIgualmente(Luego);

        Assert.Equal(EstadoPreparacion.Lista, p.Estado);
        Assert.True(p.AceptadaPorEduardo);
        Assert.Equal(VeredictoRevision.Corregir, p.Veredicto);
        Assert.Equal(Informe, p.InformeRevisorJson);
        Assert.Equal(Luego, p.Fin);
        Assert.False(p.PuedeUsarIgualmente);
        Assert.False(p.PuedeReintentar);
    }

    [Fact]
    public void Reintentar_DesdeConFallos_DaUnaCorreccionMasCadaVez()
    {
        var p = En(EstadoPreparacion.ConFallos);

        p.Reintentar(Luego);

        Assert.Equal((EstadoPreparacion.Corrigiendo, 7, 3), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal((1, 3), (p.CorreccionesExtra, p.VueltasMaximas));
        Assert.Null(p.Fin);
        Assert.True(p.EsActiva);
        Assert.False(p.QuedanCorrecciones);

        // Solo una: si el revisor vuelve a encontrar fallos, decide Eduardo otra vez.
        p.PasarARevision(Luego, null, null, null);
        Assert.Equal(EstadoPreparacion.ConFallos, p.AnotarFallos(Luego, "cuatro"));
        p.Reintentar(Luego);
        Assert.Equal((EstadoPreparacion.Corrigiendo, 4, 4), (p.Estado, p.Vuelta, p.VueltasMaximas));
    }

    [Theory]
    [InlineData(EstadoPreparacion.EnCola, 0, 0)]
    [InlineData(EstadoPreparacion.Redactando, 2, 0)]
    [InlineData(EstadoPreparacion.Revisando, 3, 0)]
    [InlineData(EstadoPreparacion.Corrigiendo, 3, 1)]
    public void Reintentar_DesdeError_VuelveAlEstadoEnElQueFalloSinGastarVuelta(EstadoPreparacion fallo, int paso, int vuelta)
    {
        var p = En(fallo);
        p.Fallar(Ahora.AddMinutes(1), "Se acabó el tiempo.");
        Assert.Equal(EstadoPreparacion.Error, p.Estado);
        Assert.Equal(fallo, p.EstadoAlFallar);
        Assert.Equal("Se acabó el tiempo.", p.Error);
        Assert.Equal(Ahora.AddMinutes(1), p.Fin);
        Assert.True(p.PuedeReintentar);
        Assert.False(p.PuedeCancelar);

        p.Reintentar(Luego);

        Assert.Equal((fallo, paso, vuelta), (p.Estado, p.Paso, p.Vuelta));
        Assert.Equal(0, p.CorreccionesExtra);
        Assert.Null(p.Error);
        Assert.Null(p.EstadoAlFallar);
        Assert.Null(p.Fin);
        Assert.Equal(Luego, p.FechaEstado);
        Assert.True(p.EsActiva);
    }

    [Fact]
    public void Fallar_RecortaElErrorASuLargo()
    {
        var p = En(EstadoPreparacion.Redactando);

        p.Fallar(Ahora, new string('x', Preparacion.LargoError + 1));

        Assert.Equal(new string('x', Preparacion.LargoError), p.Error);
    }

    [Fact]
    public void Cancelar_QuedaCanceladaYYaNoSePuedeNada()
    {
        var p = En(EstadoPreparacion.Revisando);

        p.Cancelar(Luego);

        Assert.Equal(EstadoPreparacion.Cancelada, p.Estado);
        Assert.Equal(Luego, p.Fin);
        Assert.Null(p.Error);
        Assert.False(p.EsActiva);
        Assert.False(p.PuedeCancelar);
        Assert.False(p.PuedeReintentar);
        Assert.False(p.PuedeUsarIgualmente);
    }

    [Fact]
    public void SumarCoste_AcumulaEnCualquierEstadoYNoAdmiteNegativos()
    {
        var p = En(EstadoPreparacion.Redactando);
        p.SumarCoste(0.4321m);
        p.Fallar(Ahora, "Mal");
        p.SumarCoste(0.25m);
        p.SumarCoste(0m);

        Assert.Equal(0.6821m, p.CosteUsd);
        Assert.Throws<ArgumentOutOfRangeException>(() => p.SumarCoste(-0.01m));
        Assert.Equal(0.6821m, p.CosteUsd);
    }

    [Fact]
    public void EstadosActivos_SonLosCuatroDeTrabajo()
    {
        Assert.Equal(Activos, Preparacion.EstadosActivos);
        foreach (var estado in Enum.GetValues<EstadoPreparacion>())
            Assert.Equal(Activos.Contains(estado), En(estado).EsActiva);
    }

    [Fact]
    public void PreparacionDto_EnJson_LlevaLosEnumsComoTextoYLosNombresDelContrato()
    {
        var dto = new PreparacionDto(
            Id: 3, CandidaturaId: 12, Estado: EstadoPreparacion.ConFallos, Activa: false, Paso: 6, Vuelta: 2, VueltasMaximas: 2,
            CvPartidaRuta: "CVs/CV_Ejemplo_Persona_NET.docx", Stack: "NET", ConCarta: true, CarpetaSemana: "Semana 2026-11-30",
            Veredicto: VeredictoRevision.Corregir, AceptadaPorEduardo: false,
            Fallos: [new FalloPreparacionDto(TipoDocumento.Carta, "p2.t1", "cinco proyectos", "No es verdad", "Quitarlo"),
                new FalloPreparacionDto(TipoDocumento.CV, null, null, "Ocupa dos hojas", "Acortarlo")],
            FallosDeReglas: false,
            Sugerencias: ["Acortar el titular"],
            RevisarAMano: [new AvisoAManoDto(TipoDocumento.CV, "p1.t2", "Cambia Scrum por lo que dice el perfil"), new AvisoAManoDto(null, null, "Otra cosa")],
            Cambios: ["Titular nuevo"], Puentes: ["Docker: visto en el curso"], Dudas: [],
            Documentos: [new DocumentoDto(8, 12, TipoDocumento.CV, "CV.pdf", "Candidaturas/S/CV.pdf", "Candidaturas/S", "pdf", true,
                OrigenDocumento.Preparacion, true, Ahora)],
            CosteUsd: 1.25m, Error: null, EstadoAlFallar: null, FechaAlta: Ahora, Inicio: Ahora, FechaEstado: Luego, Fin: Luego,
            PuedeCancelar: false, PuedeReintentar: true, PuedeUsarIgualmente: true,
            PuedeVolverARevisar: true, RevisandoOtraVez: false, AvisoRevision: "Claude no ha respondido a tiempo.",
            RevisionCancelada: false);

        var json = JsonSerializer.Serialize(dto, FabricaApi.Json);

        // Una línea por trozo para leerlo: el JSON de verdad va seguido.
        var esperado = """
            {"id":3,"candidaturaId":12,"estado":"ConFallos","activa":false,"paso":6,"vuelta":2,"vueltasMaximas":2,
            "cvPartidaRuta":"CVs/CV_Ejemplo_Persona_NET.docx","stack":"NET","conCarta":true,"carpetaSemana":"Semana 2026-11-30",
            "veredicto":"Corregir","aceptadaPorEduardo":false,
            "fallos":[{"documento":"Carta","tramo":"p2.t1","cita":"cinco proyectos","problema":"No es verdad","arreglo":"Quitarlo"},
            {"documento":"CV","tramo":null,"cita":null,"problema":"Ocupa dos hojas","arreglo":"Acortarlo"}],"fallosDeReglas":false,
            "sugerencias":["Acortar el titular"],
            "revisarAMano":[{"documento":"CV","tramo":"p1.t2","texto":"Cambia Scrum por lo que dice el perfil"},{"documento":null,"tramo":null,"texto":"Otra cosa"}],
            "cambios":["Titular nuevo"],"puentes":["Docker: visto en el curso"],"dudas":[],
            "documentos":[{"id":8,"candidaturaId":12,"tipo":"CV","nombreArchivo":"CV.pdf","rutaRelativa":"Candidaturas/S/CV.pdf",
            "carpeta":"Candidaturas/S","extension":"pdf","encontrado":true,"origen":"Preparacion","vigente":true,"fechaAlta":"2026-11-30T09:00:00Z"}],
            "costeUsd":1.25,"error":null,"estadoAlFallar":null,"fechaAlta":"2026-11-30T09:00:00Z","inicio":"2026-11-30T09:00:00Z",
            "fechaEstado":"2026-11-30T09:05:00Z","fin":"2026-11-30T09:05:00Z",
            "puedeCancelar":false,"puedeReintentar":true,"puedeUsarIgualmente":true,
            "puedeVolverARevisar":true,"revisandoOtraVez":false,"avisoRevision":"Claude no ha respondido a tiempo.",
            "revisionCancelada":false}
            """.ReplaceLineEndings("");
        Assert.Equal(esperado, json);
    }

    [Theory]
    [InlineData(EstadoPreparacion.EnCola, TareaAgente.Redactar, 1)]
    [InlineData(EstadoPreparacion.Redactando, TareaAgente.Redactar, 1)]
    [InlineData(EstadoPreparacion.Revisando, TareaAgente.Revisar, 2)]
    [InlineData(EstadoPreparacion.Corrigiendo, TareaAgente.Redactar, 2)]
    public void EjecucionPendiente_EnTrabajo_EsLaTareaDeSuEstadoConSuPaso(EstadoPreparacion estado, TareaAgente tarea, int paso)
    {
        Assert.Equal((tarea, paso), En(estado).EjecucionPendiente);
    }

    [Theory]
    [InlineData(EstadoPreparacion.Lista)]
    [InlineData(EstadoPreparacion.ConFallos)]
    [InlineData(EstadoPreparacion.Error)]
    [InlineData(EstadoPreparacion.Cancelada)]
    public void EjecucionPendiente_EnReposo_EsNull(EstadoPreparacion estado)
    {
        Assert.Null(En(estado).EjecucionPendiente);
    }

    [Fact]
    public void EjecucionPendiente_AlReintentarDesdeError_RepiteLaTareaConUnPasoNuevo()
    {
        var revisando = En(EstadoPreparacion.Revisando);
        revisando.Fallar(Luego, "Mal");
        revisando.Reintentar(Luego);
        Assert.Equal((TareaAgente.Revisar, 3), revisando.EjecucionPendiente);

        // Si falló en cola (no llegó a empezar), vuelve a ser el paso 1.
        var enCola = Nueva();
        enCola.Fallar(Luego, "Mal");
        enCola.Reintentar(Luego);
        Assert.Equal((TareaAgente.Redactar, 1), enCola.EjecucionPendiente);
    }

    [Fact]
    public void FallarAlPublicar_GuardaElVeredictoListaYQuedaEnErrorParaPublicarSinRevisarOtraVez()
    {
        var p = En(EstadoPreparacion.Redactando);
        p.AnotarFallos(Ahora, "2 páginas");
        p.PasarARevision(Ahora, null, null, null);
        var paso = p.Paso;

        p.FallarAlPublicar(Luego, """{"fallos":[]}""", new string('x', Preparacion.LargoError + 1));

        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Lista, VeredictoRevision.Lista, false),
            (p.Estado, p.EstadoAlFallar!.Value, p.Veredicto!.Value, p.FallosDeReglas));
        Assert.Equal(("""{"fallos":[]}""", new string('x', Preparacion.LargoError), Luego, Luego, paso),
            (p.InformeRevisorJson, p.Error, p.FechaEstado, p.Fin!.Value, p.Paso));
        Assert.True(p.FalloAlPublicar);
        Assert.True(p.PuedeReintentar);
        Assert.False(p.PuedeUsarIgualmente);
        Assert.Null(p.EjecucionPendiente);
    }

    [Fact]
    public void ReintentarPublicacion_TrasFallarAlPublicar_QuedaListaSinPasoNuevo()
    {
        var p = En(EstadoPreparacion.Revisando);
        p.FallarAlPublicar(Ahora, "{}", "No se han podido copiar.");
        var (paso, vuelta) = (p.Paso, p.Vuelta);
        var despues = Luego.AddMinutes(1);

        p.ReintentarPublicacion(despues);

        Assert.Equal((EstadoPreparacion.Lista, VeredictoRevision.Lista, paso, vuelta), (p.Estado, p.Veredicto!.Value, p.Paso, p.Vuelta));
        Assert.Equal(((string?)null, (EstadoPreparacion?)null, despues, despues), (p.Error, p.EstadoAlFallar, p.FechaEstado, p.Fin!.Value));
        Assert.False(p.AceptadaPorEduardo);
        Assert.False(p.FalloAlPublicar);
        Assert.False(p.PuedeReintentar);
        // Otra vez ya no vale: está Lista.
        Assert.Equal(CodigosPreparacion.NoReintentable, Assert.Throws<ReglaNegocioException>(() => p.ReintentarPublicacion(despues)).Codigo);
    }

    [Fact]
    public void Reintentar_TrasFallarAlPublicar_NoRepitePasos()
    {
        var p = En(EstadoPreparacion.Revisando);
        p.FallarAlPublicar(Ahora, "{}", "No se han podido copiar.");
        var antes = JsonSerializer.Serialize(p);

        var error = Assert.Throws<ReglaNegocioException>(() => p.Reintentar(Luego));

        Assert.Equal((Preparacion.MensajeOtroPaso, (string?)CodigosPreparacion.Cambiada), (error.Message, error.Codigo));
        Assert.Equal(antes, JsonSerializer.Serialize(p));
    }

    [Fact]
    public void ReintentarPublicacion_EnUnErrorDeOtroPaso_NoVale()
    {
        var p = En(EstadoPreparacion.Revisando);
        p.Fallar(Ahora, "Se acabó el tiempo.");

        var error = Assert.Throws<ReglaNegocioException>(() => p.ReintentarPublicacion(Luego));

        Assert.Equal(CodigosPreparacion.NoReintentable, error.Codigo);
        Assert.Equal((EstadoPreparacion.Error, EstadoPreparacion.Revisando), (p.Estado, p.EstadoAlFallar!.Value));
    }

    [Theory]
    [MemberData(nameof(TodosLosEstados))]
    public void CambiarInformeLista_SoloEnLista_YSinCambiarDeEstado(EstadoPreparacion estado)
    {
        var p = En(estado);
        var (paso, fecha, informe) = (p.Paso, p.FechaEstado, p.InformeRevisorJson);

        if (estado == EstadoPreparacion.Lista)
        {
            p.CambiarInformeLista("{}");
            Assert.Equal((EstadoPreparacion.Lista, paso, fecha, "{}"), (p.Estado, p.Paso, p.FechaEstado, p.InformeRevisorJson));
            return;
        }
        var error = Assert.Throws<ReglaNegocioException>(() => p.CambiarInformeLista("{}"));
        Assert.Equal(CodigosPreparacion.Cambiada, error.Codigo);
        Assert.Equal((estado, informe), (p.Estado, p.InformeRevisorJson));
    }

    public static TheoryData<EstadoPreparacion> TodosLosEstados() => new(Enum.GetValues<EstadoPreparacion>());

    // ---------------------------------------------------------------- volver a revisar

    [Theory]
    [InlineData(EstadoPreparacion.Lista)]
    [InlineData(EstadoPreparacion.ConFallos)]
    public void VolverARevisar_EmpiezaUnPasoDeRevisarSinCambiarLaVueltaNiElInforme(EstadoPreparacion desde)
    {
        var p = En(desde);
        var (paso, vuelta, veredicto, informe) = (p.Paso, p.Vuelta, p.Veredicto, p.InformeRevisorJson);

        p.VolverARevisar(Luego);

        Assert.Equal((EstadoPreparacion.Revisando, paso + 1, vuelta, desde, true),
            (p.Estado, p.Paso, p.Vuelta, p.EstadoAntesDeRevisar!.Value, p.RevisandoOtraVez));
        Assert.Equal((veredicto, informe, Luego, (DateTime?)null), (p.Veredicto, p.InformeRevisorJson, p.FechaEstado, p.Fin));
        Assert.Equal((TareaAgente.Revisar, paso + 1), p.EjecucionPendiente);
        Assert.False(p.PuedeVolverARevisar);
    }

    [Fact]
    public void VolverARevisar_ConFallosDeLasReglas_NoSePuedeYNoCambiaNada()
    {
        var p = En(EstadoPreparacion.Redactando);
        p.AnotarFallos(Ahora, Informe);
        p.AnotarFallos(Ahora, Informe);
        p.AnotarFallos(Ahora, Informe);
        Assert.Equal((EstadoPreparacion.ConFallos, true), (p.Estado, p.FallosDeReglas));
        var antes = JsonSerializer.Serialize(p);

        var error = Assert.Throws<ReglaNegocioException>(() => p.VolverARevisar(Luego));

        Assert.Equal((Preparacion.MensajeNoRevisable, CodigosPreparacion.NoRevisable), (error.Message, error.Codigo));
        Assert.False(p.PuedeVolverARevisar);
        Assert.Equal(antes, JsonSerializer.Serialize(p));
    }

    [Theory]
    [InlineData(EstadoPreparacion.Lista)]
    [InlineData(EstadoPreparacion.ConFallos)]
    public void VolverARevisar_SinFallos_QuedaListaConElVeredictoNuevo(EstadoPreparacion desde)
    {
        var p = En(desde);
        if (desde == EstadoPreparacion.ConFallos)
        {
            // Aceptada con fallos («Usarla igualmente»): si el revisor ya no ve fallos, deja de serlo.
            p.UsarIgualmente(Ahora);
            Assert.True(p.AceptadaPorEduardo);
        }
        p.VolverARevisar(Ahora);

        p.Aprobar(Luego, """{"fallos":[]}""");

        Assert.Equal((EstadoPreparacion.Lista, VeredictoRevision.Lista, false, false, (EstadoPreparacion?)null),
            (p.Estado, p.Veredicto!.Value, p.AceptadaPorEduardo, p.RevisandoOtraVez, p.EstadoAntesDeRevisar));
        Assert.Equal(("""{"fallos":[]}""", Luego, (DateTime?)Luego), (p.InformeRevisorJson, p.FechaEstado, p.Fin));
    }

    [Fact]
    public void VolverARevisar_ConFallosYCorreccionesSinGastar_QuedaEnConFallosSinCorregirSola()
    {
        var p = En(EstadoPreparacion.Lista);
        var (paso, vuelta) = (p.Paso, p.Vuelta);
        Assert.True(p.QuedanCorrecciones);
        p.VolverARevisar(Ahora);

        var queda = p.AnotarFallos(Luego, Informe);

        Assert.Equal((EstadoPreparacion.ConFallos, EstadoPreparacion.ConFallos, vuelta, paso + 1), (queda, p.Estado, p.Vuelta, p.Paso));
        Assert.Equal((VeredictoRevision.Corregir, Informe, false, false), (p.Veredicto!.Value, p.InformeRevisorJson, p.FallosDeReglas, p.RevisandoOtraVez));
        Assert.True(p.PuedeUsarIgualmente);
        Assert.True(p.PuedeVolverARevisar);

        // «Corregir otra vez» vuelve a ser una corrección normal, con su revisión normal.
        p.Reintentar(Luego);
        p.PasarARevision(Luego, null, null, null);
        Assert.Equal(EstadoPreparacion.Corrigiendo, p.AnotarFallos(Luego, Informe));
    }

    [Theory]
    [InlineData(EstadoPreparacion.Lista)]
    [InlineData(EstadoPreparacion.ConFallos)]
    public void VolverARevisar_SiFalla_VuelveComoEstabaConElAviso(EstadoPreparacion desde)
    {
        var p = En(desde);
        p.VolverARevisar(Ahora);
        var paso = p.Paso;
        var largo = new string('x', Preparacion.LargoError + 1);

        p.Fallar(Luego, largo);

        Assert.Equal((desde, paso, (string?)null, (EstadoPreparacion?)null, false),
            (p.Estado, p.Paso, p.Error, p.EstadoAlFallar, p.RevisandoOtraVez));
        Assert.Equal((new string('x', Preparacion.LargoError), Luego, (DateTime?)Luego), (p.AvisoRevision, p.FechaEstado, p.Fin));
        Assert.Equal(desde == EstadoPreparacion.Lista ? VeredictoRevision.Lista : VeredictoRevision.Corregir, p.Veredicto);
        Assert.Equal(desde == EstadoPreparacion.Lista ? null : Informe, p.InformeRevisorJson);
    }

    [Fact]
    public void VolverARevisar_SiSeCancela_VuelveComoEstabaYLaAceptacionSeMantiene()
    {
        var p = En(EstadoPreparacion.ConFallos);
        p.UsarIgualmente(Ahora);
        p.VolverARevisar(Ahora);

        p.Cancelar(Luego);

        Assert.Equal((EstadoPreparacion.Lista, true, Preparacion.MensajeRevisionCancelada, false, true),
            (p.Estado, p.AceptadaPorEduardo, p.AvisoRevision, p.RevisandoOtraVez, p.RevisionCancelada));
        Assert.Equal(VeredictoRevision.Corregir, p.Veredicto);

        // El aviso se va al empezar otro paso.
        p.VolverARevisar(Luego);
        Assert.Null(p.AvisoRevision);
    }

    [Fact]
    public void VolverARevisar_ElAvisoSeBorraAlQuedarselaAsiYAlCambiarElInformeDeUnaLista()
    {
        var conFallos = En(EstadoPreparacion.ConFallos);
        conFallos.VolverARevisar(Ahora);
        conFallos.Fallar(Luego, "Claude no ha respondido a tiempo.");
        Assert.NotNull(conFallos.AvisoRevision);

        conFallos.UsarIgualmente(Luego);

        Assert.Null(conFallos.AvisoRevision);

        var lista = En(EstadoPreparacion.Lista);
        lista.VolverARevisar(Ahora);
        lista.Fallar(Luego, "Claude no ha respondido a tiempo.");

        lista.CambiarInformeLista("{}");

        Assert.Null(lista.AvisoRevision);
    }

    [Fact]
    public void VolverARevisar_SiFallaAlPublicar_QuedaEnErrorParaVolverACopiar()
    {
        var p = En(EstadoPreparacion.ConFallos);
        p.VolverARevisar(Ahora);

        p.FallarAlPublicar(Luego, "{}", "No se han podido copiar.");

        Assert.Equal((EstadoPreparacion.Error, true, false), (p.Estado, p.FalloAlPublicar, p.RevisandoOtraVez));
        p.ReintentarPublicacion(Luego);
        Assert.Equal(EstadoPreparacion.Lista, p.Estado);
    }
}
