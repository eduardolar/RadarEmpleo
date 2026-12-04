using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las reglas que Claude no puede saltarse al redactar (<see cref="ReglasCandidatura.Comprobar"/>): cada una por sus dos
/// lados, con un CV y una carta inventados.
/// </summary>
public class ReglasCandidaturaTests
{
    private const string Libre = "p2.t1";
    private const string JuntoAIdiomas = "p4.t2";

    private const string ArregloCifra = "Quítala o usa una cifra que ya esté en el CV de partida. No la escribas tampoco con letra.";
    private const string ArregloCantidad = "Quítala o usa una que ya esté en el CV de partida. No la escribas tampoco con letra.";
    private const string ArregloInvisible = "Escribe el texto solo con letras, cifras, espacios y signos de puntuación corrientes.";
    private const string ProblemaEmpresa = "Queda el nombre de la empresa para la que se hizo el documento de partida.";

    private static readonly Tramo[] Cv =
    [
        new("p1.t1", "Lucía Ejemplo Prueba", Fijo: true),
        new(Libre, "Desarrolladora backend con 12 años de experiencia en .NET y dos años al frente de un equipo.", Fijo: false),
        new("p3.t1", "2019 – 2024 · Talleres Imaginarios", Fijo: true),
        new("p3.t2", "Reduje un 40 % el tiempo de despliegue y migré 30.000 registros.", Fijo: false),
        new("p4.t1", "Inglés: B2. Francés: nivel medio.", Fijo: true),
        new(JuntoAIdiomas, "Uso diario en reuniones con clientes.", Fijo: false),
        new("p5.t1", "https://ejemplo.org/lucia", Fijo: true),
        new("p5.t2", "lucia@ejemplo.org", Fijo: true),
    ];

    private static readonly Tramo[] Carta =
    [
        new("c1.t1", "Madrid, 14 de marzo", Fijo: true),
        new("c2.t1", "Me dirijo a ustedes por la vacante publicada.", Fijo: false),
    ];

    private static IReadOnlyList<FalloCandidatura> ConCambioEnCv(string texto, string tramo = Libre) =>
        ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, CambiosCv = [new(tramo, texto)] });

    private static FalloCandidatura ElUnico(IReadOnlyList<FalloCandidatura> fallos) => Assert.Single(fallos);

    // ---- Lo que vale -------------------------------------------------------------------------------------------

    [Fact]
    public void Comprobar_SinCambios_NoHayFallos()
    {
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, Carta = Carta, PaginasCv = 1, PaginasCarta = 1 }));
    }

    [Fact]
    public void Comprobar_CambiosQueSoloReordenanLoQueYaHabia_NoHayFallos()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            CambiosCv =
            [
                new(Libre, "Desarrolladora backend (.NET, APIs y SQL) con 12 años de experiencia; dos años al frente de un equipo."),
                new("p3.t2", "Migré 30.000 registros sin paradas y reduje un 40 % el tiempo de despliegue."),
            ],
            PaginasCv = 1,
            Carta = Carta,
            CambiosCarta = [new("c2.t1", "Les escribo por la vacante de desarrolladora backend: llevo 12 años con .NET.")],
            PaginasCarta = 1,
        });

        Assert.Empty(fallos);
    }

    // ---- Una página por documento ------------------------------------------------------------------------------

    [Fact]
    public void Comprobar_ElCvOcupaDosPaginas_FallaSinTramoNiCita()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, PaginasCv = 2 });

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, null, "", "El CV ocupa 2 páginas y tiene que caber en una.",
            "Acorta los tramos que has cambiado hasta que quepa en una página."), ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_LaCartaOcupaTresPaginas_FallaLaCartaYNoElCv()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, PaginasCv = 1, Carta = Carta, PaginasCarta = 3 });

        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, null, "", "La carta ocupa 3 páginas y tiene que caber en una.",
            "Acorta los tramos que has cambiado hasta que quepa en una página."), ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_PaginasSinContarTodavia_NoFalla()
    {
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, PaginasCv = null, Carta = Carta, PaginasCarta = null }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Comprobar_PaginasImposibles_Lanza(int paginas)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, PaginasCv = paginas }));
    }

    // ---- Los ids existen y no son fijos ------------------------------------------------------------------------

    [Fact]
    public void Comprobar_TramoQueNoExiste_SoloDiceEso()
    {
        // El texto lleva una cifra nueva, pero de un cambio que no se va a aplicar no se dice nada más.
        var fallos = ConCambioEnCv("Con 99 certificaciones.", tramo: "p9.t9");

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, "p9.t9", "Con 99 certificaciones.",
            "El tramo «p9.t9» no existe en este documento.",
            "Usa solo los identificadores de tramo que se te han dado, tal como están escritos."), ElUnico(fallos));
    }

    [Theory]
    [InlineData("P2.T1")]
    [InlineData("p2.t1 ")]
    [InlineData("")]
    public void Comprobar_TramoEscritoDeOtraManera_NoExiste(string tramo)
    {
        Assert.Equal($"El tramo «{tramo}» no existe en este documento.", ElUnico(ConCambioEnCv("Texto corriente.", tramo)).Problema);
    }

    [Fact]
    public void Comprobar_TramoFijo_NoSePuedeCambiar()
    {
        var fallos = ConCambioEnCv("Inglés: C2.", tramo: "p4.t1");

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, "p4.t1", "Inglés: C2.", "El tramo «p4.t1» es fijo y no se puede cambiar.",
            "Quita este cambio: los tramos fijos se quedan como están."), ElUnico(fallos));
    }

    // ---- Los datos de un texto corrido que se reescribe ---------------------------------------------------------

    private const string ArregloDatosDelTramo =
        "Deja las fechas, los años y los niveles de idioma de este tramo tal como estaban: reescribe solo el resto.";

    /// <summary>
    /// Un CV con <paramref name="partida"/> en p1.t1 (no fijo: es texto corrido) y el resto de datos en otros tramos, para que
    /// lo nuevo esté en el documento y solo falle por no estar en ese tramo.
    /// </summary>
    private static IReadOnlyList<FalloCandidatura> ConCambioEnResumen(string texto, string partida =
        "Desarrolladora backend desde 2019 con .NET, Azure y metodologías ágiles, al frente de un equipo de producto pequeño y muy autónomo.",
        string tramo = "p1.t1")
    {
        Tramo[] cv =
        [
            new("p1.t1", partida, Fijo: false),
            new("p2.t1", "Ciclo de DAM · marzo de 2015 – 2017 · 3 años de prácticas", Fijo: true),
            new("p3.t1", "Titular", Fijo: false),
            new("p4.t1", "Idiomas: francés C1; alemán fluido; catalán bilingüe.", Fijo: true),
        ];
        return ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(tramo, texto)] });
    }

    private static FalloCandidatura DelTramo(string cita, string problema) =>
        new(TipoDocumento.CV, "p1.t1", cita, problema, ArregloDatosDelTramo);

    [Fact]
    public void Comprobar_UnTextoCorridoQueConservaSusDatos_NoFalla()
    {
        Assert.Empty(ConCambioEnResumen("Desarrolladora backend desde 2019 con .NET y metodologías ágiles."));
        Assert.Empty(ConCambioEnResumen("Backend .NET (2019) con inglés B2 y 2 años de Azure.",
            partida: "Desarrolladora backend con inglés B2, 2 años de Azure y .NET desde 2019, en equipos de producto pequeños y muy autónomos."));
        // Los niveles y las cantidades se pueden quitar; los años, no.
        Assert.Empty(ConCambioEnResumen("Backend .NET desde 2019.",
            partida: "Desarrolladora backend con inglés B2, 2 años de Azure y .NET desde 2019, en equipos de producto pequeños y muy autónomos."));
    }

    [Fact]
    public void Comprobar_UnTramoSinAniosNiNivelesQueLlevaUnoDelDocumento_NoFallaComoHastaAhora() =>
        Assert.Empty(ConCambioEnResumen("Backend .NET desde 2015", tramo: "p3.t1"));

    [Fact]
    public void Comprobar_UnTextoCorridoQueCambiaSuAnioPorOtroDelDocumento_FallaElNuevoYElQueFalta()
    {
        Assert.Equal(
        [
            DelTramo("2015", "El año «2015» no estaba en este tramo del documento de partida."),
            DelTramo("", "Falta el año «2019», que estaba en este tramo del documento de partida.")
        ], ConCambioEnResumen("Desarrolladora backend desde 2015 con .NET y metodologías ágiles."));
    }

    [Fact]
    public void Comprobar_UnTextoCorridoQueQuitaUnAnio_Falla()
    {
        Assert.Equal([DelTramo("", "Falta el año «2019», que estaba en este tramo del documento de partida.")],
            ConCambioEnResumen("Desarrolladora backend con .NET y metodologías ágiles."));
    }

    [Fact]
    public void Comprobar_DeJuniorASeniorCambiandoElFinDelRango_Falla()
    {
        Assert.Equal([DelTramo("", "Falta el año «2022», que estaba en este tramo del documento de partida.")],
            ConCambioEnResumen("Senior en Talleres Imaginarios (2019 – actualidad), con .NET y Azure.",
                partida: "Junior en Talleres Imaginarios (2019 – 2022), con .NET y Azure en un equipo de producto pequeño, autónomo y con mucha responsabilidad."));
    }

    [Fact]
    public void Comprobar_UnMesCambiadoConElMismoAnio_Falla()
    {
        Assert.Equal(
        [
            DelTramo("", "La fecha «marzo de 2019» no estaba en este tramo del documento de partida."),
            DelTramo("", "Falta la fecha «enero de 2019», que estaba en este tramo del documento de partida.")
        ], ConCambioEnResumen("Backend .NET desde marzo de 2019.",
            partida: "Desarrolladora backend con .NET desde enero de 2019, en equipos de producto pequeños y muy autónomos, con Azure y metodologías ágiles."));
    }

    private const string ConInglesB2 =
        "Desarrolladora backend con inglés B2 y .NET, en equipos de producto pequeños y muy autónomos, con Azure y metodologías ágiles.";

    [Theory]
    [InlineData("Backend .NET con inglés C1.", "C1")] // C1 está en el CV, pero del francés
    [InlineData("Backend .NET con inglés bilingüe.", "bilingüe")] // bilingüe está en el CV, pero del catalán
    public void Comprobar_UnNivelDeIdiomaCambiadoPorOtroDelDocumento_Falla(string texto, string cita)
    {
        Assert.Equal([DelTramo(cita, $"El nivel de idioma «{cita}» no estaba así en este tramo del documento de partida.")],
            ConCambioEnResumen(texto, partida: ConInglesB2));
    }

    [Theory]
    [InlineData("Desarrolladora backend con francés C1 e inglés B2, en equipos de producto pequeños y muy autónomos, con Azure y metodologías ágiles.",
        "Backend .NET con nivel B2 de inglés y C1 de francés.")]
    [InlineData("Desarrolladora backend con inglés B2 y francés C1, en equipos de producto pequeños y muy autónomos, con Azure y metodologías ágiles.",
        "Backend .NET con francés C1 y un B2 de inglés.")]
    public void Comprobar_LosMismosNivelesConSuIdiomaEnOtroOrden_NoFalla(string partida, string texto) =>
        Assert.Empty(ConCambioEnResumen(texto, partida: partida));

    [Fact]
    public void Comprobar_DosNivelesIntercambiadosEntreSusIdiomas_Falla()
    {
        Assert.Equal(
        [
            DelTramo("C1", "El nivel de idioma «C1» no estaba así en este tramo del documento de partida."),
            DelTramo("B2", "El nivel de idioma «B2» no estaba así en este tramo del documento de partida.")
        ], ConCambioEnResumen("Backend .NET con inglés C1 y francés B2.",
            partida: "Desarrolladora backend con inglés B2 y francés C1, en equipos de producto pequeños y muy autónomos, con Azure y metodologías ágiles."));
    }

    [Fact]
    public void Comprobar_AñadirFrancesFluidoAUnTextoCorrido_Falla()
    {
        var fallo = ElUnico(ConCambioEnResumen("Backend .NET con inglés B2 y francés fluido.", partida: ConInglesB2));

        Assert.Equal(("p1.t1", ArregloDatosDelTramo), (fallo.Tramo, fallo.Arreglo));
        Assert.Contains("fluido", fallo.Cita, StringComparison.Ordinal);
    }

    [Fact]
    public void Comprobar_DosAniosDeExperienciaQuePasanATres_Falla()
    {
        Assert.Equal([DelTramo("3 años", "La cantidad «3 años» no estaba en este tramo del documento de partida.")],
            ConCambioEnResumen("Backend .NET desde 2019, con 3 años de Azure.",
                partida: "Desarrolladora backend desde 2019 con 2 años de Azure, en equipos de producto pequeños y muy autónomos, con metodologías ágiles."));
    }

    [Fact]
    public void Comprobar_UnTextoCorridoConUnAnioQueNoEstaEnElDocumento_FallaLaCifraYElQueFalta()
    {
        Assert.Equal(
        [
            new FalloCandidatura(TipoDocumento.CV, "p1.t1", "2012", "La cifra «2012» no está en el CV de partida.", ArregloCifra),
            DelTramo("", "Falta el año «2019», que estaba en este tramo del documento de partida.")
        ], ConCambioEnResumen("Desarrolladora backend desde 2012 con .NET y metodologías ágiles."));
    }

    [Fact]
    public void Comprobar_DosCambiosAlMismoTramo_FallaElSegundo()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            CambiosCv = [new(Libre, "Primera versión."), new(Libre, "Segunda versión.")],
        });

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "Segunda versión.", "El tramo «p2.t1» tiene más de un cambio.",
            "Deja un solo cambio por tramo."), ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_UnTramoDelCvEnLosCambiosDeLaCarta_NoExisteEnLaCarta()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, Carta = Carta, CambiosCarta = [new(Libre, "Texto corriente.")] });

        var fallo = ElUnico(fallos);
        Assert.Equal(TipoDocumento.Carta, fallo.Documento);
        Assert.Equal("El tramo «p2.t1» no existe en este documento.", fallo.Problema);
    }

    // ---- Cifras -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Desarrolladora con 15 años de experiencia.", "15")]
    [InlineData("Subí la cobertura de tests al 85 %.", "85")]
    [InlineData("Subí la cobertura de tests al 85%.", "85")]
    [InlineData("Banda salarial de 45.000 € brutos.", "45.000")]
    [InlineData("En el sector desde 2011.", "2011")]
    [InlineData("Migré 3,5 millones de registros.", "3,5")]
    [InlineData("Con １５ años de experiencia.", "15")] // dígitos de ancho completo
    [InlineData("Con ١٥ certificaciones.", "١٥")] // dígitos arábigos
    [InlineData("Equipo de 30 personas.", "30")] // «30.000» no da permiso para «30»
    [InlineData("Con Angular 17 en producción.", "17")] // una versión de dos dígitos también es un dato
    [InlineData("Rendimiento 10x mejor.", "10")] // con una letra detrás sigue siendo una cifra
    [InlineData("Guardias de 24h.", "24")]
    [InlineData("Equipo de 15personas.", "15")]
    [InlineData("Formación de 15h en seguridad.", "15")]
    [InlineData("Banda salarial de 45k.", "45")] // la cifra; la cantidad «45k» no se apunta otra vez
    [InlineData("Nota media de 9.5 sobre 9.", "9.5")] // no va detrás de una tecnología: no es una versión
    [InlineData("Rendimiento 2.5 veces mayor.", "2.5")]
    [InlineData("Despliegues 2.5x más rápidos.", "2.5")]
    [InlineData("Con python 3.8 en producción.", "3.8")] // en minúsculas no se reconoce la tecnología
    public void Comprobar_CifraQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"La cifra «{cita}» no está en el CV de partida.", ArregloCifra),
            ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Con 12 años de experiencia.")]
    [InlineData("Reduje un 40% los tiempos.")]
    [InlineData("Migré 30000 registros.")]
    [InlineData("Migré 30,000 registros.")]
    [InlineData("Entre 2019 y 2024 en Talleres Imaginarios.")]
    [InlineData("De 2019-2024, con .NET 8 y C# 9.")] // un solo dígito sin unidad no es una cifra que vigilar
    [InlineData("Traducciones con i18n y l10n en x64, sobre k8s.")] // con una letra delante: son nombres
    [InlineData("Con a11y, OAuth2, ES2022 y HTML5.")]
    [InlineData("Autenticación con OAuth 2.0 y TLS 1.3.")] // versiones
    [InlineData("Con Python 3.8 y .NET 6.0 (Node 1.2).")]
    public void Comprobar_CifraQueYaEstabaEnElCvOQueNoEsUnaCifra_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_DosCifrasNuevasEnUnTramo_UnFalloPorCadaUnaYLaRepetidaUnaVez()
    {
        var fallos = ConCambioEnCv("En 2010 gané 25 premios; en 2010 también.");

        Assert.Equal(["2010", "25"], fallos.Select(f => f.Cita));
    }

    [Fact]
    public void Comprobar_CifrasConUnaUnidadPegadaDetras_UnFalloPorCadaUna()
    {
        Assert.Equal(["La cifra «200» no está en el CV de partida.", "La cifra «50» no está en el CV de partida."],
            ConCambioEnCv("Latencia de 200ms y 50GB de datos.").Select(f => f.Problema));
    }

    [Fact]
    public void Comprobar_VersionesConCifraDelCvDePartida_NoFallan()
    {
        Tramo[] cv = [new(Libre, "Desarrolladora full stack (.NET 8 y Angular 17).", Fijo: false)];

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = cv,
            CambiosCv = [new(Libre, "Full stack con .NET 8, Angular 17, OAuth2, ES2022, HTML5, i18n, x64, k8s y a11y.")],
        }));
    }

    [Fact]
    public void Comprobar_CifraNuevaConKDetras_SeApuntaUnaSolaVez()
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "100", "La cifra «100» no está en el CV de partida.", ArregloCifra),
            ElUnico(ConCambioEnCv("Gestioné 100k usuarios.")));
    }

    [Fact]
    public void Comprobar_CifraDelNombreDeLaEmpresaALaQueSeEscribe_ValeSoloSiEsaEsLaEmpresa()
    {
        const string texto = "Me ilusiona el proyecto de Estudio 54.";

        var conDestino = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, CambiosCv = [new(Libre, texto)], EmpresaDestino = "Estudio 54, S.L." });

        Assert.Empty(conDestino);
        Assert.Equal("La cifra «54» no está en el CV de partida.", ElUnico(ConCambioEnCv(texto)).Problema);
    }

    // ---- Cantidades: «5 años» frente a «cinco años» ----------------------------------------------------------

    [Theory]
    [InlineData("Con 5 años de experiencia en Angular.", "5 años")]
    [InlineData("Con cinco años de experiencia en Angular.", "cinco años")]
    [InlineData("Con Cinco Años de experiencia en Angular.", "Cinco Años")]
    [InlineData("Con 5+ años de experiencia en Angular.", "5+ años")]
    [InlineData("Con 5 + años de experiencia en Angular.", "5 + años")]
    [InlineData("Con 5-años de experiencia en Angular.", "5-años")]
    [InlineData("Seis meses en un proyecto de datos.", "Seis meses")]
    [InlineData("Dieciséis años programando.", "Dieciséis años")]
    [InlineData("Once años programando.", "Once años")]
    [InlineData("Veintidós meses en el proyecto.", "Veintidós meses")]
    [InlineData("Treinta y cinco meses en el proyecto.", "Treinta y cinco meses")]
    [InlineData("Más de una década de experiencia.", "una década")]
    [InlineData("Dos décadas programando.", "Dos décadas")]
    [InlineData("With 5 years of experience.", "5 years")]
    [InlineData("With five years of experience.", "five years")]
    [InlineData("Ten years of experience.", "Ten years")]
    [InlineData("A 5-year track record.", "5-year")]
    [InlineData("With 5 yrs of experience.", "5 yrs")]
    [InlineData("Two decades of experience.", "Two decades")]
    [InlineData("Mejoré un 5 % la conversión.", "5 %")]
    [InlineData("Mejoré un 5% la conversión.", "5%")]
    [InlineData("Mejoré un cinco por ciento la conversión.", "cinco por ciento")]
    [InlineData("Subí las ventas un noventa por ciento.", "noventa por ciento")]
    [InlineData("Reduje un 12 % los errores.", "12 %")] // «12» está en el CV, pero son años, no un porcentaje
    [InlineData("Gestioné 5k usuarios.", "5k")]
    [InlineData("Gestioné 5 mil usuarios.", "5 mil")]
    [InlineData("Migré 5 millones de filas.", "5 millones")]
    [InlineData("Presupuesto de 5 M€.", "5 M")]
    public void Comprobar_CantidadQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"La cantidad «{cita}» no está en el CV de partida.", ArregloCantidad),
            ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Dos años al frente de un equipo.")]
    [InlineData("2 años al frente de un equipo.")] // el CV dice «dos años»
    [InlineData("2+ años al frente de un equipo.")]
    [InlineData("A 2-year lead role.")]
    [InlineData("Doce años de experiencia en .NET.")] // el CV dice «12 años»
    [InlineData("Twelve years of experience in .NET.")]
    [InlineData("Reduje un cuarenta por ciento el tiempo de despliegue.")] // el CV dice «40 %»
    [InlineData("La oficina está a 5 m de la estación.")] // metros, no millones
    public void Comprobar_CantidadQueYaEstabaEnElCvConCifraOConLetra_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_CantidadConCifraNuevaDeDosDigitos_SeApuntaUnaSolaVez()
    {
        Assert.Equal("La cifra «15» no está en el CV de partida.", ElUnico(ConCambioEnCv("Con 15 años de experiencia.")).Problema);
    }

    // ---- Números con letra --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Quince proyectos entregados.", "Quince")]
    [InlineData("Veintidós clientes atendidos.", "Veintidós")]
    [InlineData("Treinta y cinco personas a mi cargo.", "Treinta y cinco")]
    [InlineData("Noventa despliegues sin incidencias.", "Noventa")]
    [InlineData("Twelve projects delivered and fifteen planned.", "fifteen")] // «12» está en el CV; «15», no
    public void Comprobar_NumeroConLetraDesdeDiezQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"El número «{cita}» no está en el CV de partida.",
            "Quítalo o usa un número que ya esté en el CV de partida, con cifra o con letra."), ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Doce proyectos entregados.")] // «12» está en el CV
    [InlineData("Cuarenta clientes atendidos.")] // «40» está en el CV
    [InlineData("Once in a while we deploy on Fridays.")] // «once» suelto, en inglés, es «una vez»
    [InlineData("Ten en cuenta mi experiencia.")] // «ten» suelto, en español, es del verbo «tener»
    public void Comprobar_NumeroConLetraQueYaEstabaConCifra_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_ElCvDiceElNumeroConLetra_LaCifraVale()
    {
        Tramo[] cv = [new(Libre, "Quince proyectos entregados.", Fijo: false)];

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(Libre, "Entregué 15 proyectos.")] }));
    }

    // ---- Niveles de idioma --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Inglés C1.", "C1")]
    [InlineData("Inglés (c1).", "c1")]
    [InlineData("Inglés: nivel C-1.", "C-1")]
    [InlineData("Inglés: nivel C.1.", "C.1")]
    [InlineData("Inglés: nivel C 1.", "C 1")]
    [InlineData("Inglés: nivel c 1.", "c 1")]
    [InlineData("Inglés C1+ certificado.", "C1+")]
    [InlineData("Certificado C1 de Cambridge.", "C1")] // sin nombrar el idioma
    [InlineData("Perfil bilingüe.", "bilingüe")] // sin nombrar el idioma
    [InlineData("inglés: nivel alto", "alto")]
    [InlineData("Inglés fluido en reuniones.", "fluido")]
    [InlineData("Nivel nativo de francés.", "nativo")]
    [InlineData("Francés: lengua materna.", "materna")]
    [InlineData("Inglés avanzado.", "avanzado")]
    [InlineData("Inglés profesional.", "profesional")]
    [InlineData("Excelente inglés.", "Excelente")]
    [InlineData("Experto en inglés técnico.", "Experto")]
    [InlineData("Fluent English.", "Fluent")]
    [InlineData("Speaks English fluently.", "fluently")]
    [InlineData("English fluency.", "fluency")]
    [InlineData("High level of English.", "High")]
    [InlineData("Upper level of English.", "Upper")]
    [InlineData("Advanced English.", "Advanced")]
    [InlineData("Proficient in English.", "Proficient")]
    public void Comprobar_NivelDeIdiomaQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"El nivel de idioma «{cita}» no está en el CV de partida.",
            "Quítalo o deja el nivel tal como está en el CV de partida."), ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Inglés B2.")]
    [InlineData("English B2.")] // el mismo idioma con otro nombre
    [InlineData("Inglés (b2), francés medio.")]
    [InlineData("Inglés: nivel B-2.")]
    [InlineData("Nivel medio de francés.")]
    [InlineData("Conocimientos avanzados de SQL.")] // sin idioma cerca, no son niveles
    [InlineData("Arquitecturas cloud native y comunicación fluida con el equipo.")]
    [InlineData("Experta en APIs de alto rendimiento para un equipo profesional.")]
    [InlineData("Trabajo B2B con clientes.")] // «B2» dentro de otra palabra
    [InlineData("Pasé de 4 a 1 despliegue por semana.")] // «a 1» no es el nivel A1
    public void Comprobar_NivelQueYaEstabaONoEsUnNivel_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_LenguaMaternaEnElParrafoDeLosIdiomas_FallaAunqueElTramoNoNombreElIdioma()
    {
        const string texto = "Lengua materna en reuniones con clientes.";

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, JuntoAIdiomas, "materna", "El nivel de idioma «materna» no está en el CV de partida.",
            "Quítalo o deja el nivel tal como está en el CV de partida."), ElUnico(ConCambioEnCv(texto, JuntoAIdiomas)));
        Assert.Empty(ConCambioEnCv(texto, Libre));
    }

    [Fact]
    public void Comprobar_NivelEnUnTramoCortoJuntoAlIdiomaFijo_Falla()
    {
        Tramo[] cv = [new("p4.t1", "Inglés:", Fijo: true), new(JuntoAIdiomas, "B2", Fijo: false), new(Libre, "Backend con APIs.", Fijo: false)];
        IReadOnlyList<FalloCandidatura> Con(string tramo, string texto) =>
            ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(tramo, texto)] });

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, JuntoAIdiomas, "avanzado", "El nivel de idioma «avanzado» no está en el CV de partida.",
            "Quítalo o deja el nivel tal como está en el CV de partida."), ElUnico(Con(JuntoAIdiomas, "Nivel avanzado.")));
        Assert.Empty(Con(Libre, "Nivel avanzado.")); // en otro párrafo
        Assert.Empty(Con(JuntoAIdiomas, "B2 en reuniones con clientes de alto nivel.")); // más de tres palabras
    }

    private static IReadOnlyList<FalloCandidatura> ConPartidaFullStack(string texto, string partida = "Desarrolladora full stack (.NET 8 y Angular 17) con inglés B2.")
    {
        Tramo[] cv = [new(Libre, partida, Fijo: false)];
        return ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(Libre, texto)] });
    }

    [Theory]
    [InlineData("Desarrolladora full stack (.NET 8 y Angular 17) con inglés B2, experta en APIs de alto rendimiento.")]
    [InlineData("Desarrolladora full stack (.NET 8 y Angular 17) con inglés B2 y experiencia profesional en alta disponibilidad.")]
    [InlineData("Desarrolladora full stack (.NET 8 y Angular 17) con inglés B2; SQL avanzado y apps nativas.")]
    [InlineData("Full stack developer (.NET 8, Angular 17), English B2, high-performance APIs.")]
    [InlineData("Con inglés B2. Nivel avanzado de SQL.")] // otra frase
    [InlineData("Full stack: SQL avanzado, inglés B2 y trabajo en equipo.")] // la palabra de nivel delante y una coma en medio
    [InlineData("Full stack, perfil experto, inglés B2.")]
    [InlineData("Full stack con React Native, inglés B2.")]
    public void Comprobar_PalabraDeNivelLejosDelIdioma_NoEsUnNivel(string texto)
    {
        Assert.Empty(ConPartidaFullStack(texto));
    }

    [Fact]
    public void Comprobar_GentilicioYPalabraDeNivelLejos_SoloFallaElGentilicio()
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "alemán", "El idioma o nacionalidad «alemán» no está en el CV de partida.",
            "Quítalo: solo valen los idiomas que ya están en el CV de partida."), ElUnico(ConPartidaFullStack("Para un cliente alemán: APIs de alto rendimiento.")));
    }

    [Theory]
    [InlineData("Con inglés avanzado.", "avanzado")]
    [InlineData("Con un nivel muy alto de inglés.", "alto")]
    [InlineData("Con inglés, nivel profesional.", "profesional")]
    [InlineData("Inglés casi nativo.", "nativo")]
    [InlineData("Inglés técnico avanzado.", "avanzado")]
    [InlineData("Inglés hablado y escrito fluido.", "fluido")]
    [InlineData("Spoken and written English: advanced.", "advanced")]
    [InlineData("Con C1 de inglés.", "C1")]
    [InlineData("Bilingüe. Full stack con .NET 8.", "Bilingüe")] // las claras valen aunque estén lejos
    public void Comprobar_NivelInventadoJuntoAlIdioma_SigueFallando(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"El nivel de idioma «{cita}» no está en el CV de partida.",
            "Quítalo o deja el nivel tal como está en el CV de partida."), ElUnico(ConPartidaFullStack(texto, "Con inglés B1.")));
    }

    [Fact]
    public void Comprobar_ElCvDeciaElNivelJuntoAlIdioma_ElMismoNivelVale()
    {
        Assert.Empty(ConPartidaFullStack("Inglés: nivel avanzado.", "Avanzado en inglés."));
    }

    [Fact]
    public void Comprobar_IdiomaQueNoEstabaEnElCv_FallanElIdiomaYSuNivel()
    {
        var fallos = ConCambioEnCv("Alemán básico.");

        Assert.Equal(
        [
            new FalloCandidatura(TipoDocumento.CV, Libre, "Alemán", "El idioma o nacionalidad «Alemán» no está en el CV de partida.",
                "Quítalo: solo valen los idiomas que ya están en el CV de partida."),
            new FalloCandidatura(TipoDocumento.CV, Libre, "básico", "El nivel de idioma «básico» no está en el CV de partida.",
                "Quítalo o deja el nivel tal como está en el CV de partida."),
        ], fallos);
    }

    [Theory]
    [InlineData("German")]
    [InlineData("Dutch")]
    [InlineData("Chinese")]
    [InlineData("mandarín")]
    [InlineData("Japanese")]
    [InlineData("Russian")]
    [InlineData("Arabic")]
    [InlineData("polaco")]
    [InlineData("rumano")]
    public void Comprobar_IdiomaNuevoEnCualquieraDeSusNombres_Falla(string idioma)
    {
        Assert.Equal($"El idioma o nacionalidad «{idioma}» no está en el CV de partida.", ElUnico(ConCambioEnCv($"Idiomas: {idioma}.")).Problema);
    }

    // ---- Direcciones web y correos ------------------------------------------------------------------------------

    [Theory]
    [InlineData("Mi trabajo: https://inventada.com/demo.", "https://inventada.com/demo.")]
    [InlineData("Mi trabajo: HTTP://INVENTADA.COM", "HTTP://INVENTADA.COM")]
    [InlineData("Mi trabajo: www.inventada.com", "www.inventada.com")]
    [InlineData("Otra página: https://ejemplo.org/otra", "https://ejemplo.org/otra")]
    [InlineData("Mi trabajo: ftp://inventada.com/cv.pdf", "ftp://inventada.com/cv.pdf")]
    [InlineData("Mi trabajo: veahttps://inventada.com", "https://inventada.com")] // pegada a una letra
    [InlineData("Mi trabajo: inventada.com/demo", "inventada.com/demo")] // sin «http» ni «www.», con ruta
    [InlineData("Mi trabajo: sub.inventada.es/a/b", "sub.inventada.es/a/b")]
    [InlineData("Mi trabajo: h t t p s : / / inventada.com", "h t t p s : / /")]
    [InlineData("Mi trabajo: https ://inventada.com", "https ://inventada.com")]
    [InlineData("Mi trabajo: www . inventada . com", "www .")]
    [InlineData("Mi trabajo: w w w.inventada.com", "w w w.inventada.com")]
    [InlineData("La mía, con espacios: h t t p s://ejemplo.org/lucia", "h t t p s://ejemplo.org/lucia")] // con espacios no vale ni la del CV
    [InlineData("Mi enlace: bit.ly/x", "bit.ly/x")] // cualquier dominio de primer nivel con ruta
    [InlineData("Mi trabajo: evil.io/x", "evil.io/x")]
    [InlineData("Mi trabajo: evil.net/x", "evil.net/x")]
    [InlineData("Mi trabajo: evil.co/x", "evil.co/x")]
    [InlineData("Mi trabajo: evil.museum/x", "evil.museum/x")]
    [InlineData("Mi trabajo: https:\\\\evil.io", "https:\\\\evil.io")] // el esquema con barras invertidas
    [InlineData("Mi trabajo: evil.io\\x", "evil.io\\x")]
    [InlineData("Mi trabajo: evil . com / x", "evil . com / x")] // espacios alrededor del punto y de la barra
    [InlineData("Mi trabajo: evil .com/x", "evil .com/x")]
    [InlineData("Mi trabajo: evil. com/x", "evil. com/x")] // espacio solo detrás del punto, con un dominio corriente
    [InlineData("Mi trabajo: evil. org/x", "evil. org/x")]
    [InlineData("Mi trabajo: microsoft.evil.com/x", "microsoft.evil.com/x")] // parece un espacio de nombres, pero acaba en «.com»
    [InlineData("Mi trabajo: microsoft.com/x", "microsoft.com/x")]
    [InlineData("Mi trabajo: microsoft.evil.top/x", "microsoft.evil.top/x")] // el segundo trozo no es de .NET
    [InlineData("Mi trabajo: System.Evil.Zip/x", "System.Evil.Zip/x")]
    [InlineData("Mi trabajo: system.ru/x", "system.ru/x")]
    [InlineData("Mi trabajo: microsoft.net.com/x", "microsoft.net.com/x")] // de .NET, pero acaba en un dominio corriente
    [InlineData("Mi trabajo: evil . dev / x", "evil . dev / x")] // con espacios a los dos lados, cualquier dominio
    public void Comprobar_DireccionWebQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, "Hay una dirección web que no está en el CV de partida.",
            "Quítala: solo valen las direcciones web que ya están en el CV de partida."), ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Mi trabajo: https://ejemplo.org/lucia")]
    [InlineData("Mi trabajo (https://ejemplo.org/lucia).")]
    [InlineData("Mi trabajo: http://www.ejemplo.org/lucia/")]
    [InlineData("Mi trabajo: www.ejemplo.org/lucia, entre otros.")]
    [InlineData("Mi trabajo: ejemplo.org/lucia.")]
    [InlineData("APIs HTTP y HTTPS con autenticación.")] // el protocolo, sin dirección
    [InlineData("Protocolo HTTP: cabeceras y caché.")] // «HTTP:» sin las barras
    [InlineData("Con ASP.NET/Core, Node.js/Express y Vue.js.")] // tecnologías con punto
    [InlineData("Con C#/.NET, CI/CD, TCP/IP y Node . js / Express.")] // sin nombre con punto delante de la barra, o una tecnología
    [InlineData("Experiencia en APIs. Frontend/backend con equipos.")] // un punto y seguido no es un dominio
    [InlineData("Mi trabajo: ejemplo . org / lucia")] // la del CV, con espacios en medio
    [InlineData("Mi trabajo: https:\\\\ejemplo.org\\lucia")] // la del CV, con barras invertidas
    [InlineData("Frontend con Angular y .NET/C#.")] // un espacio solo delante del punto, y «net»
    [InlineData("Backend con .NET/C#.")]
    [InlineData("Contenedores con Docker. Dev/Prod separados.")] // un punto y seguido, con un dominio que es palabra de un CV
    [InlineData("Modalidad: remoto. Online/presencial.")]
    [InlineData("Modelos con Python. AI/ML en producción.")]
    [InlineData("Serialización con System.Text.Json/Newtonsoft.")] // espacios de nombres de .NET
    [InlineData("Trazas con Microsoft.Extensions.Logging/Serilog y System.IO/streams.")]
    public void Comprobar_DireccionWebQueYaEstabaEnElCvOQueNoLoEs_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_PuntoNetConBarraEnElCvDePartida_NoEsUnaDireccion()
    {
        Tramo[] cv = [new(Libre, "Desarrolladora backend en .NET/C#.", Fijo: false)];

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(Libre, "Desarrollo backend con .NET/C#")] }));
    }

    // Tecnologías que llevan punto y barra: en el CV de partida no fallan, y si no están tampoco, porque no son
    // direcciones (que una tecnología sea nueva es cosa del revisor). Un dominio de verdad al lado sí falla.
    private static readonly Tramo[] CvConTecnologias =
    [
        new("p1.t1", "ASP.NET/Core, C#/.NET, Node.js/Express, CI/CD y TCP/IP.", Fijo: true),
        new(Libre, "Desarrollo backend.", Fijo: false),
    ];

    [Theory]
    [InlineData("Backend con ASP.NET/Core y C#/.NET; Node.js/Express, CI/CD y TCP/IP.", true)]
    [InlineData("Backend con ASP.NET/Core y C#/.NET; Node.js/Express, CI/CD y TCP/IP.", false)]
    public void Comprobar_TecnologiasConPuntoYBarra_NoSonDireccionesWeb(string texto, bool enElCvDePartida)
    {
        Tramo[] cv = enElCvDePartida ? CvConTecnologias : [new(Libre, "Desarrollo backend.", Fijo: false)];

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(Libre, texto)] }));
    }

    [Fact]
    public void Comprobar_TecnologiasEnElCvDePartida_UnDominioNuevoSigueFallando()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = CvConTecnologias,
            CambiosCv = [new(Libre, "ASP.NET/Core en evil.net/x.")],
        });

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "evil.net/x.", "Hay una dirección web que no está en el CV de partida.",
            "Quítala: solo valen las direcciones web que ya están en el CV de partida."), ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_CorreoQueNoEstabaEnElCv_Falla()
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "otra@inventada.example", "Hay un correo que no está en el CV de partida.",
            "Quítalo: solo vale el correo que ya está en el CV de partida."), ElUnico(ConCambioEnCv("Escríbeme a otra@inventada.example")));
    }

    [Theory]
    [InlineData("Escríbeme a lucia@ejemplo.org.")]
    [InlineData("Escríbeme a <LUCIA@EJEMPLO.ORG>.")]
    public void Comprobar_CorreoQueYaEstabaEnElCv_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    // ---- Invisibles, marcas de dirección y caracteres rotos -----------------------------------------------------

    [Theory]
    [InlineData("Backend\u200B con APIs.", "U+200B")] // espacio de ancho cero
    [InlineData("Backend\u202E con APIs.", "U+202E")] // cambio de dirección del texto
    [InlineData("Backend\u200F con APIs.", "U+200F")] // marca de derecha a izquierda
    [InlineData("Backend\u00AD con APIs.", "U+00AD")] // guion blando
    [InlineData("Backend\uFEFF con APIs.", "U+FEFF")] // BOM
    [InlineData("Backend\u0007 con APIs.", "U+0007")] // control
    public void Comprobar_TextoConUnCaracterQueNoSeVe_FallaYLaCitaVaSinEl(string texto, string codigo)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "Backend con APIs.", $"El texto lleva un carácter que no se ve ({codigo}).", ArregloInvisible),
            ElUnico(ConCambioEnCv(texto)));
    }

    [Fact]
    public void Comprobar_CifraPartidaConUnInvisible_SeCazaTambienLaCifra()
    {
        var fallos = ConCambioEnCv("Con 1\u200B5 años de experiencia.");

        Assert.Equal(["El texto lleva un carácter que no se ve (U+200B).", "La cifra «15» no está en el CV de partida."],
            fallos.Select(f => f.Problema));
    }

    [Theory]
    [InlineData(0xD83D)] // la primera mitad de un emoji
    [InlineData(0xDE00)] // la segunda
    [InlineData(0xFFFE)] // un código que no es de ningún carácter
    public void Comprobar_TextoConUnCaracterRoto_FallaSinLanzar(int codigo)
    {
        // Lleva además una cifra nueva: de un texto que no se puede escribir no se mira nada más.
        var fallos = ConCambioEnCv("Backend " + (char)codigo + " con 99 APIs.");

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "Backend ? con 99 APIs.",
            "El texto lleva un carácter no válido (medio emoji suelto o un código que no es de ningún carácter).", ArregloInvisible), ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_EmojiEnteroEnElCambioYCaracterRotoEnElCvDePartida_NoFallaNiLanza()
    {
        Tramo[] cv = [.. Cv, new("p9.t1", "Roto " + (char)0xDE00, Fijo: true)];
        var emoji = char.ConvertFromUtf32(0x1F600);

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = cv,
            CambiosCv = [new(Libre, $"Backend {emoji} con APIs.")],
            EmpresaCvPartida = "Rota " + (char)0xD83D,
            TextoCvBase = "Base " + (char)0xD83D,
        }));
    }

    [Fact]
    public void Comprobar_ElSaltoDeLineaDelBordeDelTramoDePartidaNoCuenta()
    {
        // El tramo de partida es «\nBackend»: el salto va en el borde, no se manda a Claude y no se reescribe.
        Tramo[] cv = [Cv[0], Tramo.Partir(Libre, "\nBackend", fijo: false)];

        var fallo = ElUnico(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(Libre, "Backend\ncon APIs.")] }));
        var sinSalto = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(Libre, "Backend con APIs.")] });

        Assert.Equal("El texto lleva más saltos de línea (1) que el tramo de partida (0).", fallo.Problema);
        Assert.Empty(sinSalto);
    }

    [Theory]
    [InlineData("Backend\ncon APIs.")]
    [InlineData("Backend\r\ncon APIs.")]
    [InlineData("Backend\u2028con APIs.")]
    public void Comprobar_MasSaltosDeLineaQueElTramoDePartida_Falla(string texto)
    {
        var fallo = ElUnico(ConCambioEnCv(texto));

        Assert.Equal("El texto lleva más saltos de línea (1) que el tramo de partida (0).", fallo.Problema);
        Assert.Equal("Escríbelo con los mismos saltos de línea que tenía el tramo, o con menos.", fallo.Arreglo);
    }

    [Fact]
    public void Comprobar_LosMismosSaltosDeLineaQueElTramoDePartida_NoFalla()
    {
        Tramo[] cv = [new(Libre, "Backend\ncon APIs.", Fijo: false)];

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = cv, CambiosCv = [new(Libre, "APIs\r\ncon backend.")] }));
    }

    [Fact]
    public void Comprobar_TextoConTildesEniesComillasYTabulador_NoFalla()
    {
        Assert.Empty(ConCambioEnCv("Diseñé «microservicios» en C#\ty .NET — ¿fiables? ¡Sí! Pingüino, €."));
    }

    // ---- Restos de la empresa del CV de partida -----------------------------------------------------------------

    private static readonly Tramo[] CvDeZarzatec =
    [
        new("p1.t1", "Lucía Ejemplo Prueba", Fijo: true),
        new(Libre, "Me ilusiona aportar a Zarzatec mi experiencia en APIs.", Fijo: false),
        new("p3.t1", "Sistemas distribuidos y mensajería.", Fijo: false),
    ];

    private static IReadOnlyList<FalloCandidatura> ConCvDeZarzatec(string? textoNuevo = null, string? cvBase = null,
        string destino = "Olmedo Digital", Tramo[]? cv = null) =>
        ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = cv ?? CvDeZarzatec,
            CambiosCv = textoNuevo is null ? [] : [new(Libre, textoNuevo)],
            EmpresaCvPartida = "Zarzatec Sistemas, S.L.",
            EmpresaDestino = destino,
            TextoCvBase = cvBase,
        });

    [Fact]
    public void Comprobar_ElNombreDeLaEmpresaDePartidaSigueEnUnTramoSinTocar_Falla()
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "Zarzatec", ProblemaEmpresa, "Reescribe este tramo sin ese nombre."),
            ElUnico(ConCvDeZarzatec()));
    }

    [Theory]
    [InlineData("En Zarzatec Sistemas quiero seguir creciendo.", "Zarzatec Sistemas")]
    [InlineData("En ZARZATECSISTEMAS quiero seguir creciendo.", "ZARZATECSISTEMAS")]
    [InlineData("Quiero crecer en zarzatec.", "zarzatec")]
    public void Comprobar_ElCambioVuelveAPonerElNombre_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, ProblemaEmpresa, "Quita ese nombre del texto."),
            ElUnico(ConCvDeZarzatec(texto)));
    }

    [Theory]
    [InlineData("Me ilusiona aportar a Olmedo Digital mi experiencia en APIs.")]
    [InlineData("Experiencia en sistemas de pagos.")] // «sistemas» es del nombre, pero no lo distingue
    [InlineData("Afición a la zarzatecnia.")] // dentro de otra palabra
    public void Comprobar_ElCambioQuitaElNombre_NoFalla(string texto)
    {
        Assert.Empty(ConCvDeZarzatec(texto));
    }

    [Theory]
    [InlineData("Zarzatec Empresa", "Busco una empresa con proyectos de APIs.")]
    [InlineData("Zarzatec Company", "APIs para una company de pagos.")]
    [InlineData("Zarzatec Corp", "APIs para la corp de pagos.")]
    [InlineData("Zarzatec Corporación", "APIs para una corporación de pagos.")]
    public void Comprobar_PalabrasDeEmpresaQueNoLaDistinguen_NoSonUnResto(string partida, string texto)
    {
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = CvDeZarzatec, CambiosCv = [new(Libre, texto)], EmpresaCvPartida = partida, EmpresaDestino = "Olmedo Digital",
        }));
    }

    [Fact]
    public void Comprobar_UnaPalabraCorrienteDelNombreDePartida_NoEsUnResto()
    {
        DatosReglasCandidatura Con(string texto) => new()
        {
            Cv = CvDeZarzatec, CambiosCv = [new(Libre, texto)], EmpresaCvPartida = "Talent.com", EmpresaDestino = "Olmedo Digital",
        };

        Assert.Empty(ReglasCandidatura.Comprobar(Con("Gestión de un talent pool con APIs.")));
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "Talent.com", ProblemaEmpresa, "Quita ese nombre del texto."),
            ElUnico(ReglasCandidatura.Comprobar(Con("APIs para Talent.com."))));
    }

    [Fact]
    public void Comprobar_ElNombreEstaTambienEnElCvBase_NoEsUnResto()
    {
        Assert.Empty(ConCvDeZarzatec(cvBase: "2015 – 2019 · Zarzatec Sistemas · Desarrolladora"));
    }

    [Fact]
    public void Comprobar_ElNombreEstaEnElCvBase_EnLaCartaSigueSiendoUnResto()
    {
        Tramo[] carta = [new(Libre, "Quiero aportar a Olmedo Digital.", Fijo: false)];

        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = [new("p1.t1", "2015 – 2019 · Zarzatec Sistemas · Desarrolladora", Fijo: true)],
            Carta = carta,
            CambiosCarta = [new(Libre, "Lo que aprendí en Zarzatec lo quiero aportar a Olmedo Digital.")],
            EmpresaCvPartida = "Zarzatec Sistemas, S.L.",
            EmpresaDestino = "Olmedo Digital",
            TextoCvBase = "2015 – 2019 · Zarzatec Sistemas · Desarrolladora",
        });

        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, Libre, "Zarzatec", ProblemaEmpresa, "Quita ese nombre del texto."), ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_ElCvBaseNoNombraLaEmpresa_SigueSiendoUnResto()
    {
        Assert.Equal("Zarzatec", ElUnico(ConCvDeZarzatec(cvBase: "2015 – 2019 · Talleres Imaginarios · Desarrolladora")).Cita);
    }

    [Fact]
    public void Comprobar_LaCandidaturaEsParaLaMismaEmpresa_NoEsUnResto()
    {
        Assert.Empty(ConCvDeZarzatec(destino: "ZARZATEC SISTEMAS SA"));
    }

    [Fact]
    public void Comprobar_ElNombreEstaEnUnTramoFijo_FallaYNoEsCorregible()
    {
        Tramo[] cv = [new("p1.t1", "Candidatura para Zarzatec", Fijo: true), new(Libre, "Experiencia en APIs.", Fijo: false)];

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, "p1.t1", "Zarzatec", ProblemaEmpresa,
            "Está en un tramo fijo, que no puedes cambiar: hace falta otro documento de partida.", Corregible: false), ElUnico(ConCvDeZarzatec(cv: cv)));
    }

    [Fact]
    public void Comprobar_ElNombreSigueEnLaCarta_FallaLaCarta()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            Carta = [new("c1.t1", "A la atención de Zarzatec Sistemas:", Fijo: false), new("c2.t1", "Quiero aportar a Olmedo.", Fijo: false)],
            EmpresaCvPartida = "Zarzatec Sistemas",
            EmpresaDestino = "Olmedo Digital",
        });

        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, "c1.t1", "Zarzatec Sistemas", ProblemaEmpresa, "Reescribe este tramo sin ese nombre."),
            ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_SinEmpresaDePartida_NoSeBuscanRestos()
    {
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = CvDeZarzatec, EmpresaDestino = "Olmedo Digital" }));
    }

    // ---- Otras empresas de las candidaturas -------------------------------------------------------------------------

    private const string ProblemaOtra = "Nombra otra empresa de las candidaturas, que no está en el CV de partida ni en la experiencia del perfil.";
    private const string ArregloOtra = "Quita ese nombre: solo valen las empresas en las que se ha trabajado y la de esta candidatura.";

    private static readonly string[] Otras =
    [
        "Zarzatec Sistemas, S.L.", "Talleres Imaginarios", "Previa Consultores", "Olmedo Digital", "IT", "Grupo Digital", "Java",
        "Cloud Solutions", "Acme",
    ];

    private static IReadOnlyList<FalloCandidatura> ConOtras(string textoCv, string? cvBase = null) =>
        ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            CambiosCv = [new(Libre, textoCv)],
            EmpresaDestino = "Olmedo Digital",
            OtrasEmpresas = Otras,
            TextoCvBase = cvBase,
        });

    [Theory]
    [InlineData("Backend en Zarzatec Sistemas con .NET.", "Zarzatec Sistemas")]
    [InlineData("Backend en ZÁRZATEC SISTEMAS con .NET.", "ZÁRZATEC SISTEMAS")] // sin mayúsculas ni tildes
    [InlineData("Backend en ZarzatecSistemas con .NET.", "ZarzatecSistemas")] // como en el nombre de un archivo
    [InlineData("Backend en Acme con .NET.", "Acme")]
    public void Comprobar_OtraEmpresaEnUnTramoCambiado_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, ProblemaOtra, ArregloOtra), ElUnico(ConOtras(texto)));
    }

    [Theory]
    [InlineData("Backend con .NET en Talleres Imaginarios.")] // ya está en el CV de partida
    [InlineData("Backend con .NET para Olmedo Digital.")] // la de destino
    [InlineData("Backend con Java y cloud; experiencia IT en un grupo digital.")] // nombres de 1-2 letras o corrientes
    [InlineData("Backend en Zarzatec, con .NET.")] // solo una palabra del nombre
    [InlineData("Backend con .NET en Acmeísta.")] // dentro de otra palabra
    public void Comprobar_OtraEmpresaQueNoCuenta_NoFalla(string texto)
    {
        Assert.Empty(ConOtras(texto));
    }

    [Fact]
    public void Comprobar_OtraEmpresaQueEstaEnLaExperienciaDelPerfil_NoFalla()
    {
        Assert.Empty(ConOtras("Backend con .NET en Previa Consultores.", cvBase: "- Previa Consultores, desarrolladora .NET."));
        Assert.Equal("Previa Consultores", ElUnico(ConOtras("Backend con .NET en Previa Consultores.")).Cita);
    }

    [Fact]
    public void Comprobar_OtraEmpresaEnUnTramoSinCambiar_NoFalla()
    {
        Tramo[] cv = [new(Libre, "Proyecto para Zarzatec Sistemas.", Fijo: false), new("p3.t1", "Backend.", Fijo: false)];

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = cv, CambiosCv = [new("p3.t1", "Backend con APIs.")], EmpresaDestino = "Olmedo Digital", OtrasEmpresas = Otras,
        }));
    }

    [Fact]
    public void Comprobar_OtraEmpresaQueEsParteDelNombreDeDestino_NoFalla()
    {
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv, CambiosCv = [new(Libre, "Backend con .NET para Acme Ficticia.")], EmpresaDestino = "Acme Ficticia", OtrasEmpresas = Otras,
        }));
    }

    private static IReadOnlyList<FalloCandidatura> ConOtra(string otra, string textoCv, string? perfil = null, Tramo[]? cv = null) =>
        ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = cv ?? Cv, CambiosCv = [new(Libre, textoCv)], EmpresaDestino = "Olmedo Digital", OtrasEmpresas = [otra], TextoCvBase = perfil,
        });

    /// <summary>
    /// Solo la experiencia del perfil y el CV de partida dan por bueno el nombre de otra empresa; la oferta ya no (su texto,
    /// descargado o pegado, no lo escribe la persona): eso se prueba en <see cref="ManejadorRedactarTests"/>.
    /// </summary>
    [Theory]
    [InlineData("Google", "Despliegues en Google Cloud con .NET.", "Experiencia: 2019-2024, despliegues en Google Cloud.")]
    [InlineData("Oracle", "Consultas en Oracle y SQL Server.", "Experiencia: bases de datos Oracle y SQL Server.")]
    public void Comprobar_OtraEmpresaQueSaleEnElPerfilOEnElCvDePartida_NoFalla(string otra, string texto, string perfil)
    {
        Assert.Empty(ConOtra(otra, texto, perfil));
        Assert.Empty(ConOtra(otra, texto, cv: [.. Cv, new Tramo("p9.t1", perfil, Fijo: true)]));
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, otra, ProblemaOtra, ArregloOtra), ElUnico(ConOtra(otra, texto)));
    }

    [Theory]
    [InlineData("Mi meta es aprender Kubernetes.")]
    [InlineData("Metas cumplidas: meta trimestral de entregas.")]
    public void Comprobar_OtraEmpresaDeUnaPalabraEnMinusculas_NoFalla(string texto)
    {
        Assert.Empty(ConOtra("Meta", texto));
    }

    [Theory]
    [InlineData("Mi meta: entrar en Meta.", "Meta")] // la minúscula no cuenta, pero la otra sí
    [InlineData("Backend en META con .NET.", "META")] // toda en mayúsculas
    public void Comprobar_OtraEmpresaDeUnaPalabraConSuMayuscula_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, ProblemaOtra, ArregloOtra), ElUnico(ConOtra("Meta", texto)));
    }

    [Theory]
    [InlineData("Atento a los detalles y a la calidad.")] // al principio del texto
    [InlineData("Backend con APIs. Atento a los detalles.")] // detrás de «. »
    [InlineData("¡Me encanta! Atento a todo.")] // detrás de «! »
    [InlineData("¿Por qué yo? Atento a todo.")] // detrás de «? »
    public void Comprobar_OtraEmpresaConSoloLaInicialAPrincipioDeFrase_NoFalla(string texto)
    {
        Assert.Empty(ConOtra("Atento", texto));
    }

    [Fact]
    public void Comprobar_OtraEmpresaConSoloLaInicialAPrincipioDeLinea_NoFalla()
    {
        Tramo[] cv = [new(Libre, "Backend." + (char)10 + "APIs.", Fijo: false)];

        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = cv, CambiosCv = [new(Libre, "Backend con APIs." + (char)10 + "Atento a los detalles.")], OtrasEmpresas = ["Atento"],
        }));
    }

    [Theory]
    [InlineData("Trabajé en Atento con .NET.", "Atento")]
    [InlineData("ATENTO a los detalles.", "ATENTO")] // toda en mayúsculas cuenta siempre
    [InlineData("Backend con APIs.Atento a todo.", "Atento")] // sin espacio detrás del punto no es otra frase
    public void Comprobar_OtraEmpresaConSoloLaInicialFueraDelPrincipioDeFrase_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, ProblemaOtra, ArregloOtra), ElUnico(ConOtra("Atento", texto)));
    }

    // ---- La carta nombra la empresa de destino --------------------------------------------------------------------

    private static IReadOnlyList<FalloCandidatura> ConCarta(string? textoCarta, string destino = "Olmedo Digital") =>
        ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            Carta = Carta,
            CambiosCarta = textoCarta is null ? [] : [new("c2.t1", textoCarta)],
            EmpresaDestino = destino,
            OtrasEmpresas = Otras,
        });

    [Theory]
    [InlineData("Me dirijo a Olmedo Digital por la vacante.", "Olmedo Digital")]
    [InlineData("Me dirijo a OLMEDO por la vacante.", "Olmedo Digital")] // una palabra que la distingue
    [InlineData("Me dirijo a NTT por la vacante.", "NTT Data, S.L.")] // de tres letras también
    [InlineData("Me dirijo a Mercedes-Benz por la vacante.", "Mercedes-Benz.io")] // partido por lo que no es letra ni número
    [InlineData("Me dirijo a Hewlett-Packard por la vacante.", "Hewlett Packard")]
    [InlineData("Me dirijo a Hewlett Packard por la vacante.", "Hewlett-Packard")]
    [InlineData("Me dirijo a BBVA por la vacante.", "Banco Bilbao Vizcaya Argentaria, S.A.")] // sus iniciales
    [InlineData("Me dirijo a la CAM por la vacante.", "Caja de Ahorros del Mediterráneo")] // sin las palabras de enlace
    [InlineData("Me dirijo a CON por la vacante.", "Compañía Operadora Nacional")] // unas iniciales que son una palabra, en mayúsculas
    [InlineData("Me dirijo a El Corte Inglés por la vacante.", "El Corte Inglés")]
    public void Comprobar_LaCartaNombraLaEmpresaDeDestino_NoFalla(string texto, string destino)
    {
        Assert.Empty(ConCarta(texto, destino));
    }

    [Theory]
    [InlineData("Trabajo a diario en inglés con clientes.", "El Corte Inglés")] // un idioma no la nombra
    [InlineData("Me dirijo a ustedes por la vacante en español.", "Banco Español de Crédito")]
    [InlineData("Me dirijo a HP por la vacante.", "Hewlett Packard")] // con dos palabras no hay iniciales
    [InlineData("Trabajaré con su equipo en la vacante.", "Compañía Operadora Nacional")] // las iniciales, solo en mayúsculas
    [InlineData("Me dirijo a bbva por la vacante.", "Banco Bilbao Vizcaya Argentaria, S.A.")]
    public void Comprobar_LaCartaSoloNombraUnaPalabraQueNoLaDistingue_Falla(string texto, string destino)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, null, "", $"La carta no nombra a la empresa a la que va dirigida ({destino}).",
            $"Nombra a {destino} en alguno de los tramos que puedes cambiar."), ElUnico(ConCarta(texto, destino)));
    }

    [Theory]
    [InlineData(null)] // la carta de partida, sin cambios
    [InlineData("Me dirijo a ustedes por la vacante digital.")] // «digital» no la distingue
    public void Comprobar_LaCartaNoNombraLaEmpresaDeDestino_Falla(string? texto)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, null, "", "La carta no nombra a la empresa a la que va dirigida (Olmedo Digital).",
            "Nombra a Olmedo Digital en alguno de los tramos que puedes cambiar."), ElUnico(ConCarta(texto)));
    }

    [Fact]
    public void Comprobar_UnaCartaParaOtraEmpresa_FallaPorLasDosCosas()
    {
        Assert.Equal(
        [
            new FalloCandidatura(TipoDocumento.Carta, "c2.t1", "Zarzatec Sistemas", ProblemaOtra, ArregloOtra),
            new FalloCandidatura(TipoDocumento.Carta, null, "", "La carta no nombra a la empresa a la que va dirigida (Olmedo Digital).",
                "Nombra a Olmedo Digital en alguno de los tramos que puedes cambiar."),
        ], ConCarta("Me encantaría unirme a Zarzatec Sistemas."));
    }

    [Fact]
    public void Comprobar_SinCartaOSinEmpresaDeDestino_NoSeMiraSiLaNombra()
    {
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, EmpresaDestino = "Olmedo Digital" }));
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, Carta = Carta }));
    }

    // ---- Largo máximo por tramo ---------------------------------------------------------------------------------

    [Fact]
    public void Comprobar_TramoDelCvEnElLargoMaximo_NoFalla()
    {
        Assert.Empty(ConCambioEnCv(new string('a', ReglasCandidatura.LargoMaximoCv)));
    }

    [Fact]
    public void Comprobar_TramoDelCvUnCaracterMasLargo_FallaConLaCitaRecortada()
    {
        var fallo = ElUnico(ConCambioEnCv(new string('a', ReglasCandidatura.LargoMaximoCv + 1)));

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, new string('a', 299) + "…",
            "El texto tiene 601 caracteres y el máximo de un tramo es 600.", "Acórtalo a 600 caracteres como mucho."), fallo);
        Assert.Equal(ReglasCandidatura.LargoMaximoCampo, fallo.Cita.Length);
    }

    [Fact]
    public void Comprobar_TramoDemasiadoLargo_SoloDiceEsoYNoMiraLoQueLleva()
    {
        var fallos = ConCambioEnCv("Con 99 certificaciones y https://inventada.com. " + new string('a', ReglasCandidatura.LargoMaximoCv));

        Assert.Equal("El texto tiene 648 caracteres y el máximo de un tramo es 600.", ElUnico(fallos).Problema);
    }

    [Theory]
    [InlineData(1200, 0)]
    [InlineData(1201, 1)]
    public void Comprobar_TramoDeLaCarta_TieneSuPropioLargoMaximo(int largo, int fallosEsperados)
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            Carta = Carta,
            CambiosCarta = [new("c2.t1", new string('a', largo))],
        });

        Assert.Equal(fallosEsperados, fallos.Count);
        Assert.All(fallos, f => Assert.Equal("El texto tiene 1201 caracteres y el máximo de un tramo es 1200.", f.Problema));
    }

    // ---- La carta -----------------------------------------------------------------------------------------------

    [Fact]
    public void Comprobar_EnLaCartaValeLoDelCvYLoDeLaCartaDePartida_EnElCvSoloLoDelCv()
    {
        const string texto = "El 14 de marzo vi su oferta; llevo 12 años con .NET.";

        var enCarta = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, Carta = Carta, CambiosCarta = [new("c2.t1", texto)] });
        var enCv = ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = Cv, Carta = Carta, CambiosCv = [new(Libre, texto)] });

        Assert.Empty(enCarta);
        Assert.Equal("La cifra «14» no está en el CV de partida.", ElUnico(enCv).Problema);
    }

    [Fact]
    public void Comprobar_CifraNuevaEnLaCarta_FallaLaCarta()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            Carta = Carta,
            CambiosCarta = [new("c2.t1", "He dirigido equipos de 25 personas.")],
        });

        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, "c2.t1", "25", "La cifra «25» no está en el CV de partida.", ArregloCifra), ElUnico(fallos));
    }

    // ---- Límites conocidos --------------------------------------------------------------------------------------

    /// <summary>
    /// Lo que estas reglas NO cazan, porque sin entender el texto no se puede: queda para el revisor (Revisar) y para
    /// Eduardo. Si algún día una de estas se caza, este test falla y hay que moverla a su regla.
    /// </summary>
    [Theory]
    [InlineData("Experta en Kubernetes, Rust y computación cuántica.")] // una tecnología inventada, escrita con palabras
    [InlineData("Directora de tecnología en Talleres Imaginarios.")] // un cargo que no tuvo
    [InlineData("Un lustro de experiencia.")] // una duración sin número ni unidad conocida
    [InlineData("Más de dos años al frente de un equipo.")] // «más de» delante de una duración que sí estaba
    [InlineData("Cinco largos años de experiencia.")] // una palabra entre el número y «años»
    [InlineData("Al frente de un equipo de 8 personas.")] // una cifra de un solo dígito sin unidad
    [InlineData("Cinco proyectos entregados.")] // un número con letra por debajo de diez, sin unidad
    [InlineData("Francés B2.")] // el nivel que tenía otro idioma
    [InlineData("Me defiendo bien hablando con clientes de Londres.")] // un nivel de idioma sin nombrar el idioma ni el nivel
    [InlineData("Mi página: inventada punto com.")] // una dirección escrita con palabras
    [InlineData("Mi página: inventada.com")] // un dominio sin «http», sin «www.» y sin ruta
    public void Comprobar_LimitesConocidos_NoSeCazan(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_LimiteConocido_PalabraDeNivelEnOtroTramoDelParrafoDeLosIdiomas_NoSeCaza()
    {
        Assert.Empty(ConCambioEnCv("Nivel avanzado en reuniones con clientes.", JuntoAIdiomas));
    }
}
