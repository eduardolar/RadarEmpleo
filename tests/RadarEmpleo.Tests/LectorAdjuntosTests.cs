using System.Security.Cryptography;
using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="LectorAdjuntos"/> sobre una carpeta Curriculum temporal: qué PDF se adjuntan, qué se rechaza y con qué 409.
/// Sin BD: los documentos se construyen a mano como los deja la publicación de la preparación.
/// </summary>
public sealed class LectorAdjuntosTests : IDisposable
{
    private const int CandidaturaId = 12, PreparacionId = 5, CvId = 1, CartaId = 2;
    private const string Semana = "Semana 2026-10-26 (26 oct - 1 nov)";
    private const string CarpetaSemana = $"Candidaturas/{Semana}";

    private readonly string _base = Path.Combine(Path.GetTempPath(), $"radar-adjuntos-{Guid.NewGuid():N}");
    private readonly string _carpeta;
    private readonly OpcionesCorreo _opciones = new();
    private readonly Preparacion _preparacion;

    public LectorAdjuntosTests()
    {
        _carpeta = Path.Combine(_base, "Curriculum");
        Directory.CreateDirectory(_carpeta);
        _preparacion = Preparacion.Nueva(CandidaturaId, "CV_Ana.docx", "NET", true, Semana, new DateTime(2026, 10, 27, 10, 0, 0, DateTimeKind.Utc));
        _preparacion.Id = PreparacionId;
    }

    public void Dispose() => Directory.Delete(_base, recursive: true);

    private LectorAdjuntos Lector => new(new RutasCurriculum(_carpeta), _opciones);

    private static byte[] Pdf(string texto) => Encoding.ASCII.GetBytes($"%PDF-1.7\n{texto}\n%%EOF");

    private static string Hash(byte[] contenido) => Convert.ToHexStringLower(SHA256.HashData(contenido));

    /// <summary>Un documento publicado por la preparación, con su archivo en <paramref name="relativa"/> y su hash.</summary>
    private Documento Doc(int id, TipoDocumento tipo, string relativa, byte[]? contenido = null, bool escribir = true)
    {
        var bytes = contenido ?? Pdf(tipo.ToString());
        if (escribir)
        {
            var ruta = Path.GetFullPath(Path.Combine(_carpeta, relativa));
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            File.WriteAllBytes(ruta, bytes);
        }
        return new Documento
        {
            Id = id, CandidaturaId = CandidaturaId, PreparacionId = PreparacionId, Tipo = tipo, Vigente = true,
            Origen = OrigenDocumento.Preparacion, NombreArchivo = Path.GetFileName(relativa), RutaRelativa = relativa, HashSha256 = Hash(bytes)
        };
    }

    private Documento Cv(byte[]? contenido = null) => Doc(CvId, TipoDocumento.CV, $"{CarpetaSemana}/CV_Ana.pdf", contenido);
    private Documento Carta(byte[]? contenido = null) => Doc(CartaId, TipoDocumento.Carta, $"{CarpetaSemana}/Carta_Ana.pdf", contenido);

    private static void Es409(ReglaNegocioException error, string codigo, string mensaje) =>
        Assert.Equal((codigo, mensaje), (error.Codigo, error.Message));

    [Fact]
    public void Leer_ElCvYLaCartaDeLaPreparacion_ConLosMismosBytesQueSuHash()
    {
        var deOtraCandidatura = Doc(3, TipoDocumento.CV, $"{CarpetaSemana}/CV_Otra.pdf");
        deOtraCandidatura.CandidaturaId = 99;
        var manual = Doc(4, TipoDocumento.CV, $"{CarpetaSemana}/CV_Manual.pdf");
        manual.Origen = OrigenDocumento.Manual;
        var viejo = Doc(0, TipoDocumento.Carta, $"{CarpetaSemana}/Carta_Vieja.pdf");
        viejo.Vigente = false;

        var leidos = Lector.Leer(_preparacion, [Carta(), deOtraCandidatura, manual, viejo, Cv()]);

        Assert.Equal([new AdjuntoEnvio(CvId, "CV_Ana.pdf", Pdf("CV").Length, Hash(Pdf("CV"))),
            new AdjuntoEnvio(CartaId, "Carta_Ana.pdf", Pdf("Carta").Length, Hash(Pdf("Carta")))], leidos.Select(l => l.Adjunto));
        Assert.Equal([Pdf("CV"), Pdf("Carta")], leidos.Select(l => l.Contenido));
        Assert.Equal([TipoDocumento.CV, TipoDocumento.Carta], leidos.Select(l => l.Tipo));
    }

    [Theory]
    [InlineData("../fuera/CV_Ana.pdf")]
    [InlineData("Archivo/CV_Ana.pdf")]
    [InlineData("CV_Ana.pdf")]
    [InlineData("Candidaturas/Semana 2026-10-19 (19 - 25 oct)/CV_Ana.pdf")]
    [InlineData($"{CarpetaSemana}/viejos/CV_Ana.pdf")]
    [InlineData($"{CarpetaSemana}/CV_Ana.docx")]
    public void Leer_UnPdfFueraDeLaCarpetaDeLaSemanaONoPdf_Da409SinAdjuntos(string ruta)
    {
        var cv = Doc(CvId, TipoDocumento.CV, ruta);

        var error = Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [cv]));

        var nombre = Path.GetFileName(ruta);
        Es409(error, CodigosEnvio.SinAdjuntos, (nombre.EndsWith(".pdf") ? $"«{nombre}»" : "Uno de los documentos") +
            " no es un PDF de la carpeta de la semana de la preparación: no se puede adjuntar.");
        Assert.Null(Lector.Tamano(cv, Semana));
    }

    [Fact]
    public void Leer_UnPdfQueNoEmpiezaPorLaCabecera_Da409SinAdjuntos()
    {
        var error = Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [Cv(Encoding.ASCII.GetBytes("<html>no</html>"))]));

        Es409(error, CodigosEnvio.SinAdjuntos, "«CV_Ana.pdf» no es un PDF de la carpeta de la semana de la preparación: no se puede adjuntar.");
    }

    [Fact]
    public void Leer_UnPdfCambiadoTrasLaRevision_Da409AdjuntoCambiado()
    {
        var cv = Cv();
        File.WriteAllBytes(Path.Combine(_carpeta, cv.RutaRelativa), Pdf("retocado en Word"));

        var error = Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [cv]));

        Es409(error, CodigosEnvio.AdjuntoCambiado, "«CV_Ana.pdf» ha cambiado desde que se revisó: no se envía un PDF distinto del " +
                                                   "revisado. Vuelve a dejarlo como estaba o prepara la candidatura otra vez.");
    }

    [Fact]
    public void Leer_SinLaHuellaDeLaRevision_Da409SinAdjuntos()
    {
        var cv = Cv();
        cv.HashSha256 = null;

        var error = Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [cv]));

        Es409(error, CodigosEnvio.SinAdjuntos, "«CV_Ana.pdf» no tiene la huella de la revisión, así que no se puede saber si es " +
                                               "el PDF revisado: prepara la candidatura otra vez.");
    }

    [Fact]
    public void Leer_UnPdfQueNoEsta_Da409SinAdjuntos()
    {
        var cv = Doc(CvId, TipoDocumento.CV, $"{CarpetaSemana}/CV_Ana.pdf", escribir: false);

        var error = Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [cv]));

        Es409(error, CodigosEnvio.SinAdjuntos, "No se ha podido leer «CV_Ana.pdf»: puede que esté abierto en otro programa o que se " +
                                               "haya movido o borrado. Ciérralo o déjalo en su sitio y vuelve a intentarlo.");
        Assert.Null(Lector.Tamano(cv, Semana));
    }

    [Fact]
    public void Leer_SinCvDeLaPreparacion_Da409SinAdjuntos()
    {
        var cv = Cv();
        cv.PreparacionId = 6;

        Es409(Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [cv, Carta()])), CodigosEnvio.SinAdjuntos, Envio.MensajeSinAdjuntos);
    }

    [Fact]
    public void Leer_DeMasDelMaximo_Da409AdjuntosDemasiadoGrandesEnMegasConComa()
    {
        var grande = new byte[2_000_000];
        "%PDF-"u8.CopyTo(grande);
        var mediano = grande[..1_000_000];

        var juntos = Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [Cv(grande), Carta(mediano)]));
        _opciones.MaximoAdjuntosBytes = 1_500_000;
        var solo = Assert.Throws<ReglaNegocioException>(() => Lector.Leer(_preparacion, [Cv(grande)]));

        Es409(juntos, CodigosEnvio.AdjuntosDemasiadoGrandes, "Los adjuntos ocupan 2,9 MB y el máximo son 2,5 MB: quita la carta o reduce el PDF.");
        Es409(solo, CodigosEnvio.AdjuntosDemasiadoGrandes, "«CV_Ana.pdf» ocupa 1,9 MB y el máximo son 1,4 MB.");
    }

    [Theory]
    [InlineData(new[] { CartaId }, LectorAdjuntos.MensajeSinCv)]
    [InlineData(new int[0], LectorAdjuntos.MensajeSinCv)]
    [InlineData(new[] { CvId, 3 }, LectorAdjuntos.MensajeAdjuntosNoValidos)]
    public void Leer_ElegidosSinElCvOAjenos_400EnAdjuntosIds(int[] elegidos, string mensaje)
    {
        var error = Assert.Throws<ValidacionException>(() => Lector.Leer(_preparacion, [Cv(), Carta()], elegidos));

        Assert.Equal((mensaje, "adjuntosIds"), (error.Message, error.Campo));
    }

    [Fact]
    public void Leer_SoloElCv_NoLeeLaCarta()
    {
        var carta = Carta();
        File.Delete(Path.Combine(_carpeta, carta.RutaRelativa));

        Assert.Equal([CvId], Lector.Leer(_preparacion, [Cv(), carta], [CvId]).Select(l => l.Adjunto.DocumentoId));
    }

    [Fact]
    public void LeerParaBorrador_SiFallaSoloLaCarta_VaElCvConUnAviso()
    {
        var cambiada = Carta();
        File.WriteAllBytes(Path.Combine(_carpeta, cambiada.RutaRelativa), Pdf("otra carta"));

        var conCartaCambiada = Lector.LeerParaBorrador(_preparacion, [Cv(), cambiada]);
        _opciones.MaximoAdjuntosBytes = Pdf("CV").Length + Pdf("Carta").Length - 1;
        var conDemasiado = Lector.LeerParaBorrador(_preparacion, [Cv(), Carta()]);

        Assert.Equal([CvId], conCartaCambiada.Adjuntos.Select(a => a.Adjunto.DocumentoId));
        Assert.Equal("La carta no va adjunta: «Carta_Ana.pdf» ha cambiado desde que se revisó: no se envía un PDF distinto del " +
                     "revisado. Vuelve a dejarlo como estaba o prepara la candidatura otra vez.", conCartaCambiada.AvisoCarta);
        Assert.Equal([CvId], conDemasiado.Adjuntos.Select(a => a.Adjunto.DocumentoId));
        Assert.Equal("La carta no va adjunta: con ella los adjuntos ocuparían 0 MB y el máximo son 0 MB.", conDemasiado.AvisoCarta);
    }

    [Fact]
    public void LeerParaBorrador_ConTodoEnRegla_SinAviso_YSiFallaElCv_Su409()
    {
        var bien = Lector.LeerParaBorrador(_preparacion, [Cv(), Carta()]);
        var cv = Cv();
        cv.HashSha256 = new string('0', 64);

        Assert.Equal([CvId, CartaId], bien.Adjuntos.Select(a => a.Adjunto.DocumentoId));
        Assert.Null(bien.AvisoCarta);
        Assert.Equal(CodigosEnvio.AdjuntoCambiado, Assert.Throws<ReglaNegocioException>(() => Lector.LeerParaBorrador(_preparacion, [cv, Carta()])).Codigo);
    }

    [Fact]
    public void Tamano_ElDelDiscoEnLaCarpetaDeLaSemana_YNullEnOtra()
    {
        var cv = Cv();

        Assert.Equal((long?)Pdf("CV").Length, Lector.Tamano(cv, Semana));
        Assert.Null(Lector.Tamano(cv, "Semana 2026-10-19 (19 - 25 oct)"));
    }

    [FactSoloWindows("los enlaces duros se crean con mklink y se detectan con la API de Windows")]
    public void Tamano_UnEnlaceDuro_Null()
    {
        var dni = Path.Combine(_carpeta, "Documentos personales", "DNI.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(dni)!);
        File.WriteAllBytes(dni, Pdf("dni"));
        var cv = Doc(CvId, TipoDocumento.CV, $"{CarpetaSemana}/CV_Ana.pdf", escribir: false);
        Directory.CreateDirectory(Path.Combine(_carpeta, CarpetaSemana));
        RutaSeguraTests.Mklink("/H", Path.Combine(_carpeta, CarpetaSemana, "CV_Ana.pdf"), dni);

        Assert.Null(Lector.Tamano(cv, Semana));
    }
}
