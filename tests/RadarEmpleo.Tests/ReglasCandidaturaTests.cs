using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las reglas que Claude no puede saltarse al redactar (<see cref="ReglasCandidatura.Comprobar"/>): cada una por sus dos
/// lados, con un CV y una carta inventados.
/// </summary>
public class ReglasCandidaturaTests
{
    private const string Libre = "p2.t1";

    private static readonly Tramo[] Cv =
    [
        new("p1.t1", "Lucía Ejemplo Prueba", Fijo: true),
        new(Libre, "Desarrolladora backend con 12 años de experiencia en .NET y dos años al frente de un equipo.", Fijo: false),
        new("p3.t1", "2019 – 2024 · Talleres Imaginarios", Fijo: true),
        new("p3.t2", "Reduje un 40 % el tiempo de despliegue y migré 30.000 registros.", Fijo: false),
        new("p4.t1", "Inglés: B2. Francés: nivel medio.", Fijo: true),
        new("p5.t1", "https://ejemplo.invalid/lucia", Fijo: true),
    ];

    private static readonly Tramo[] Carta =
    [
        new("c1.t1", "Madrid, 14 de marzo", Fijo: true, TipoDocumento.Carta),
        new("c2.t1", "Me dirijo a ustedes por la vacante publicada.", Fijo: false, TipoDocumento.Carta),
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
    public void Comprobar_CifraQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"La cifra «{cita}» no está en el CV de partida.",
            "Quítala o usa una cifra que ya esté en el CV de partida."), ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Con 12 años de experiencia.")]
    [InlineData("Reduje un 40% los tiempos.")]
    [InlineData("Migré 30000 registros.")]
    [InlineData("Migré 30,000 registros.")]
    [InlineData("Entre 2019 y 2024 en Talleres Imaginarios.")]
    [InlineData("De 2019-2024, con .NET 8 y C# 9.")] // un solo dígito no es una cifra que vigilar
    public void Comprobar_CifraQueYaEstabaEnElCv_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_DosCifrasNuevasEnUnTramo_UnFalloPorCadaUnaYLaRepetidaUnaVez()
    {
        var fallos = ConCambioEnCv("En 2010 gané 25 premios; en 2010 también.");

        Assert.Equal(["2010", "25"], fallos.Select(f => f.Cita));
    }

    // ---- Duraciones: «5 años» frente a «cinco años» ----------------------------------------------------------

    [Theory]
    [InlineData("Con 5 años de experiencia en Angular.", "5 años")]
    [InlineData("Con cinco años de experiencia en Angular.", "cinco años")]
    [InlineData("Con Cinco Años de experiencia en Angular.", "Cinco Años")]
    [InlineData("Con 5+ años de experiencia en Angular.", "5+ años")]
    [InlineData("Seis meses en un proyecto de datos.", "Seis meses")]
    [InlineData("Dieciséis años programando.", "Dieciséis años")]
    [InlineData("With 5 years of experience.", "5 years")]
    public void Comprobar_DuracionQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"La duración «{cita}» no está en el CV de partida.",
            "Quítala o usa una duración que ya esté en el CV de partida."), ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Dos años al frente de un equipo.")]
    [InlineData("2 años al frente de un equipo.")] // el CV dice «dos años»
    [InlineData("2+ años al frente de un equipo.")]
    [InlineData("Doce años de experiencia en .NET.")] // el CV dice «12 años»
    public void Comprobar_DuracionQueYaEstabaEnElCvConCifraOConLetra_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_DuracionConCifraNuevaDeDosDigitos_SeApuntaUnaSolaVez()
    {
        Assert.Equal("La cifra «15» no está en el CV de partida.", ElUnico(ConCambioEnCv("Con 15 años de experiencia.")).Problema);
    }

    // ---- Niveles de idioma --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Inglés C1.", "C1")]
    [InlineData("Inglés (c1).", "c1")]
    [InlineData("Inglés: nivel C-1.", "C-1")]
    [InlineData("Inglés C1+ certificado.", "C1+")]
    [InlineData("inglés: nivel alto", "alto")]
    [InlineData("Inglés fluido en reuniones.", "fluido")]
    [InlineData("Bilingüe en inglés.", "Bilingüe")]
    [InlineData("Nivel nativo de francés.", "nativo")]
    [InlineData("Inglés avanzado.", "avanzado")]
    [InlineData("Conocimientos avanzados de SQL.", "avanzados")] // «avanzado» no estaba: no entra ni hablando de otra cosa
    [InlineData("Inglés profesional.", "profesional")]
    public void Comprobar_NivelDeIdiomaQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, $"El nivel de idioma «{cita}» no está en el CV de partida.",
            "Quítalo o deja el nivel tal como está en el CV de partida."), ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Inglés B2.")]
    [InlineData("Inglés (b2), francés medio.")]
    [InlineData("Inglés: nivel B-2.")]
    [InlineData("Nivel medio de francés.")]
    [InlineData("APIs de alto rendimiento para un equipo profesional.")] // sin idioma en el tramo, «alto» no es un nivel
    [InlineData("Trabajo B2B con clientes.")] // «B2» dentro de otra palabra
    public void Comprobar_NivelQueYaEstabaONoEsUnNivel_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    [Fact]
    public void Comprobar_IdiomaQueNoEstabaEnElCv_FallanElIdiomaYSuNivel()
    {
        var fallos = ConCambioEnCv("Alemán básico.");

        Assert.Equal(
        [
            new FalloCandidatura(TipoDocumento.CV, Libre, "Alemán", "El idioma «Alemán» no está en el CV de partida.",
                "Quita ese idioma: solo valen los que ya están en el CV de partida."),
            new FalloCandidatura(TipoDocumento.CV, Libre, "básico", "El nivel de idioma «básico» no está en el CV de partida.",
                "Quítalo o deja el nivel tal como está en el CV de partida."),
        ], fallos);
    }

    // ---- Direcciones web ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Mi trabajo: https://inventada.example/demo.", "https://inventada.example/demo.")]
    [InlineData("Mi trabajo: HTTP://INVENTADA.EXAMPLE", "HTTP://INVENTADA.EXAMPLE")]
    [InlineData("Mi trabajo: www.inventada.example", "www.inventada.example")]
    [InlineData("Otra página: https://ejemplo.invalid/otra", "https://ejemplo.invalid/otra")]
    [InlineData("Mi trabajo: h t t p s : / / inventada.example", "h t t p s : / /")]
    [InlineData("Mi trabajo: https ://inventada.example", "https ://inventada.example")]
    [InlineData("Mi trabajo: www . inventada . example", "www .")]
    [InlineData("Mi trabajo: w w w.inventada.example", "w w w.inventada.example")]
    [InlineData("La mía, con espacios: h t t p s://ejemplo.invalid/lucia", "h t t p s://ejemplo.invalid/lucia")] // con espacios no vale ni la del CV
    public void Comprobar_DireccionWebQueNoEstabaEnElCv_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita, "Hay una dirección web que no está en el CV de partida.",
            "Quítala: solo valen las direcciones web que ya están en el CV de partida."), ElUnico(ConCambioEnCv(texto)));
    }

    [Theory]
    [InlineData("Mi trabajo: https://ejemplo.invalid/lucia")]
    [InlineData("Mi trabajo (https://ejemplo.invalid/lucia).")]
    [InlineData("Mi trabajo: http://www.ejemplo.invalid/lucia/")]
    [InlineData("Mi trabajo: www.ejemplo.invalid/lucia, entre otros.")]
    [InlineData("APIs HTTP y HTTPS con autenticación.")] // el protocolo, sin dirección
    public void Comprobar_DireccionWebQueYaEstabaEnElCv_NoFalla(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }

    // ---- Invisibles y marcas de dirección -----------------------------------------------------------------------

    [Theory]
    [InlineData("Backend\u200B con APIs.", "U+200B")] // espacio de ancho cero
    [InlineData("Backend\u202E con APIs.", "U+202E")] // cambio de dirección del texto
    [InlineData("Backend\u200F con APIs.", "U+200F")] // marca de derecha a izquierda
    [InlineData("Backend\u00AD con APIs.", "U+00AD")] // guion blando
    [InlineData("Backend\uFEFF con APIs.", "U+FEFF")] // BOM
    [InlineData("Backend\u0007 con APIs.", "U+0007")] // control
    public void Comprobar_TextoConUnCaracterQueNoSeVe_FallaYLaCitaVaSinEl(string texto, string codigo)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "Backend con APIs.", $"El texto lleva un carácter que no se ve ({codigo}).",
            "Escribe el texto solo con letras, cifras, espacios y signos de puntuación corrientes."), ElUnico(ConCambioEnCv(texto)));
    }

    [Fact]
    public void Comprobar_CifraPartidaConUnInvisible_SeCazaTambienLaCifra()
    {
        var fallos = ConCambioEnCv("Con 1\u200B5 años de experiencia.");

        Assert.Equal(["El texto lleva un carácter que no se ve (U+200B).", "La cifra «15» no está en el CV de partida."],
            fallos.Select(f => f.Problema));
    }

    [Theory]
    [InlineData("Backend\ncon APIs.")]
    [InlineData("Backend\r\ncon APIs.")]
    [InlineData("Backend\u2028con APIs.")]
    public void Comprobar_TextoConSaltoDeLinea_Falla(string texto)
    {
        var fallo = ElUnico(ConCambioEnCv(texto));

        Assert.Equal("El texto lleva un salto de línea y un tramo es una sola línea.", fallo.Problema);
        Assert.Equal("Escríbelo seguido, sin saltos de línea.", fallo.Arreglo);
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
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, "Zarzatec",
            "Queda el nombre de la empresa para la que se hizo el documento de partida.",
            "Reescribe este tramo sin ese nombre."), ElUnico(ConCvDeZarzatec()));
    }

    [Theory]
    [InlineData("En Zarzatec Sistemas quiero seguir creciendo.", "Zarzatec Sistemas")]
    [InlineData("En ZARZATECSISTEMAS quiero seguir creciendo.", "ZARZATECSISTEMAS")]
    [InlineData("Quiero crecer en zarzatec.", "zarzatec")]
    public void Comprobar_ElCambioVuelveAPonerElNombre_Falla(string texto, string cita)
    {
        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, Libre, cita,
            "Queda el nombre de la empresa para la que se hizo el documento de partida.",
            "Quita ese nombre del texto."), ElUnico(ConCvDeZarzatec(texto)));
    }

    [Theory]
    [InlineData("Me ilusiona aportar a Olmedo Digital mi experiencia en APIs.")]
    [InlineData("Experiencia en sistemas de pagos.")] // «sistemas» es del nombre, pero no lo distingue
    [InlineData("Afición a la zarzatecnia.")] // dentro de otra palabra
    public void Comprobar_ElCambioQuitaElNombre_NoFalla(string texto)
    {
        Assert.Empty(ConCvDeZarzatec(texto));
    }

    [Fact]
    public void Comprobar_ElNombreEstaTambienEnElCvBase_NoEsUnResto()
    {
        Assert.Empty(ConCvDeZarzatec(cvBase: "2015 – 2019 · Zarzatec Sistemas · Desarrolladora"));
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
    public void Comprobar_ElNombreEstaEnUnTramoFijo_FallaYDiceQueNoSePuedeCorregir()
    {
        Tramo[] cv = [new("p1.t1", "Candidatura para Zarzatec", Fijo: true), new(Libre, "Experiencia en APIs.", Fijo: false)];

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, "p1.t1", "Zarzatec",
            "Queda el nombre de la empresa para la que se hizo el documento de partida.",
            "Está en un tramo fijo, que no puedes cambiar: hace falta otro documento de partida."), ElUnico(ConCvDeZarzatec(cv: cv)));
    }

    [Fact]
    public void Comprobar_ElNombreSigueEnLaCarta_FallaLaCarta()
    {
        var fallos = ReglasCandidatura.Comprobar(new DatosReglasCandidatura
        {
            Cv = Cv,
            Carta = [new("c1.t1", "A la atención de Zarzatec Sistemas:", Fijo: false, TipoDocumento.Carta)],
            EmpresaCvPartida = "Zarzatec Sistemas",
            EmpresaDestino = "Olmedo Digital",
        });

        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, "c1.t1", "Zarzatec Sistemas",
            "Queda el nombre de la empresa para la que se hizo el documento de partida.",
            "Reescribe este tramo sin ese nombre."), ElUnico(fallos));
    }

    [Fact]
    public void Comprobar_SinEmpresaDePartida_NoSeBuscanRestos()
    {
        Assert.Empty(ReglasCandidatura.Comprobar(new DatosReglasCandidatura { Cv = CvDeZarzatec, EmpresaDestino = "Olmedo Digital" }));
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

        Assert.Equal(new FalloCandidatura(TipoDocumento.Carta, "c2.t1", "25", "La cifra «25» no está en el CV de partida.",
            "Quítala o usa una cifra que ya esté en el CV de partida."), ElUnico(fallos));
    }

    // ---- Límites conocidos --------------------------------------------------------------------------------------

    /// <summary>
    /// Lo que estas reglas NO cazan, porque sin entender el texto no se puede: queda para el revisor (Revisar) y para
    /// Eduardo. Si algún día una de estas se caza, este test falla y hay que moverla a su regla.
    /// </summary>
    [Theory]
    [InlineData("Experta en Kubernetes, Rust y computación cuántica.")] // una tecnología inventada, escrita con palabras
    [InlineData("Directora de tecnología en Talleres Imaginarios.")] // un cargo que no tuvo
    [InlineData("Más de una década de experiencia.")] // una duración sin número
    [InlineData("Más de dos años al frente de un equipo.")] // «más de» delante de una duración que sí estaba
    [InlineData("Cinco largos años de experiencia.")] // una palabra entre el número y «años»
    [InlineData("Al frente de un equipo de 8 personas.")] // una cifra de un solo dígito sin «años» ni «meses»
    [InlineData("Subí las ventas un noventa por ciento.")] // un porcentaje con letra
    [InlineData("Francés B2.")] // el nivel que tenía otro idioma
    [InlineData("Me defiendo bien hablando con clientes de Londres.")] // un nivel de idioma sin nombrar el idioma ni el nivel
    [InlineData("Mi página: inventada punto example.")] // una dirección sin «http» ni «www.»
    [InlineData("Mi página: inventada.example/demo")]
    public void Comprobar_LimitesConocidos_NoSeCazan(string texto)
    {
        Assert.Empty(ConCambioEnCv(texto));
    }
}
