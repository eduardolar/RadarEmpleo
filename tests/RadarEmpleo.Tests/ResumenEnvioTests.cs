using System.Security.Cryptography;
using System.Text;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>El resumen de un envío (<see cref="ResumenEnvio.Hash"/>): JSON canónico, estable y sensible a cada dato.</summary>
public class ResumenEnvioTests
{
    private static readonly string HashCv = new('a', 64), HashCarta = new('b', 64);
    private static readonly AdjuntoEnvio Cv = new(7, "CV_Ana_NET.pdf", 120_000, HashCv);
    private static readonly AdjuntoEnvio Carta = new(9, "Carta_Inditec.pdf", 50_000, HashCarta);

    private static string Hash(string de = "ana@hotmail.example", string para = "rrhh@inditec.example", string asunto = "Candidatura: Dev – Ana",
        string cuerpo = "Hola:\nAdjunto mi CV.", params AdjuntoEnvio[] adjuntos) =>
        ResumenEnvio.Hash(de, para, asunto, cuerpo, adjuntos.Length == 0 ? [Cv, Carta] : adjuntos);

    [Fact]
    public void Hash_EsElSha256DelJsonCanonico_ConEsteTextoExacto()
    {
        const string json = """{"de":"ana@hotmail.example","para":"rrhh@inditec.example","asunto":"Candidatura: Dev – Ana","cuerpo":"Hola:\nAdjunto mi CV.","adjuntos":[{"documentoId":7,"nombre":"CV_Ana_NET.pdf","bytes":120000,"sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},{"documentoId":9,"nombre":"Carta_Inditec.pdf","bytes":50000,"sha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}]}""";

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))), Hash());
    }

    [Fact]
    public void Hash_EsEstable_ConUnValorFijo()
    {
        // Si cambia, los borradores guardados con la versión anterior darán «ResumenCambiado» al confirmar: que sea a propósito.
        Assert.Equal("1a982cbaa3af7f01a279b5cf02bd22cf89299952e57dd41423986a404d0819f0", Hash());
        Assert.Equal(Hash(), Hash());
    }

    [Fact]
    public void Hash_NoDependeDelOrdenDeLosAdjuntos_NiDeEspaciosMayusculasOSaltosQueSeEnvianIgual()
    {
        Assert.Equal(Hash(), Hash(adjuntos: [Carta, Cv]));
        Assert.Equal(Hash(), Hash(para: "  RRHH@Inditec.EXAMPLE "));
        Assert.Equal(Hash(), Hash(de: " Ana@Hotmail.EXAMPLE "));
        Assert.Equal(Hash(), Hash(cuerpo: "Hola:\r\nAdjunto mi CV."));
        Assert.Equal(Hash(), Hash(adjuntos: [Cv with { Sha256 = HashCv.ToUpperInvariant() }, Carta]));
    }

    [Fact]
    public void Hash_CambiaConCualquierDatoQueSeEnvia()
    {
        var hashes = new[]
        {
            Hash(),
            Hash(para: "otra@inditec.example"),
            Hash(de: "otra@hotmail.example"),
            Hash(de: ""),
            Hash(asunto: "Candidatura: Dev – Ana."),
            Hash(asunto: " Candidatura: Dev – Ana"),
            Hash(cuerpo: "Hola:\nAdjunto mi CV. "),
            Hash(adjuntos: [Cv]),
            Hash(adjuntos: [Cv with { DocumentoId = 8 }, Carta]),
            Hash(adjuntos: [Cv with { Nombre = "CV.pdf" }, Carta]),
            Hash(adjuntos: [Cv with { Bytes = 120_001 }, Carta]),
            Hash(adjuntos: [Cv with { Sha256 = new string('c', 64) }, Carta]),
            ResumenEnvio.Hash("ana@hotmail.example", "rrhh@inditec.example", "Candidatura: Dev – Ana", "Hola:\nAdjunto mi CV.", [])
        };

        Assert.Equal(hashes.Length, hashes.Distinct().Count());
        Assert.All(hashes, h => Assert.True(ResumenEnvio.EsHash(h) && h == h.ToLowerInvariant()));
    }

    [Fact]
    public void Hash_ConUnAdjuntoMalFormado_LanzaArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Hash(adjuntos: [Cv with { Nombre = " " }]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Hash(adjuntos: [Cv with { Bytes = -1 }]));
        Assert.Throws<ArgumentException>(() => Hash(adjuntos: [Cv with { Sha256 = new string('a', 63) }]));
        Assert.Throws<ArgumentException>(() => Hash(adjuntos: [Cv with { Sha256 = new string('g', 64) }]));
        Assert.Throws<ArgumentException>(() => Hash(adjuntos: [Cv, Cv with { Nombre = "Otro.pdf" }]));
        // Aquí y no en los datos de la teoría: xUnit cambia un sustituto suelto por U+FFFD al pasarlo.
        Assert.False(ResumenEnvio.EsNombrePdf("CV" + (char)0xD800 + ".pdf"));
        Assert.Throws<ArgumentException>(() => Hash(adjuntos: [Cv with { Nombre = "CV" + (char)0xD800 + ".pdf" }]));
    }

    public static TheoryData<string?, bool> NombresDeAdjunto() => new()
    {
        { "CV_Ana_NET.pdf", true },
        { "Carta Inditec (2).PDF", true },
        { "CV " + char.ConvertFromUtf32(0x1F468) + (char)0x200D + char.ConvertFromUtf32(0x1F469) + ".pdf", true },
        { new string('a', 256) + ".pdf", true },
        { new string('a', 257) + ".pdf", false },
        { ".pdf", false },
        { "   .pdf", false },
        { "CV.docx", false },
        { "CV.pdf.exe", false },
        { "Semana/CV.pdf", false },
        { "CV:Ana.pdf", false },
        { "CV*.pdf", false },
        { "CV?.pdf", false },
        { "CV<1>.pdf", false },
        { "CV|Ana.pdf", false },
        { "CV" + '"' + "Ana.pdf", false },
        { "..\\CV.pdf", false },
        { "CV" + (char)10 + ".pdf", false },
        { "CV" + (char)9 + ".pdf", false },
        { "CV" + (char)0x202E + "fdp.exe.pdf", false },
        { "CV" + (char)0x200B + ".pdf", false },
        { "", false },
        { null, false }
    };

    [Theory]
    [MemberData(nameof(NombresDeAdjunto))]
    public void EsNombrePdf_SoloUnNombreDePdfSinCarpetasNiControles_YElHashLoExige(string? nombre, bool vale)
    {
        Assert.Equal(vale, ResumenEnvio.EsNombrePdf(nombre));
        if (vale) Assert.True(ResumenEnvio.EsHash(Hash(adjuntos: [Cv with { Nombre = nombre! }])));
        else Assert.ThrowsAny<ArgumentException>(() => Hash(adjuntos: [Cv with { Nombre = nombre! }]));
    }

    [Theory]
    [InlineData("0123456789abcdefABCDEF0123456789abcdef0123456789abcdef0123456789", true)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg", false)]
    [InlineData(null, false)]
    public void EsHash_Solo64Hexadecimales(string? texto, bool esperado)
    {
        Assert.Equal(esperado, ResumenEnvio.EsHash(texto));
    }

    private const string Enlace = "https://www.linkedin.com/jobs/view/1000000001";

    private static string HashPortal(CanalEnvio canal = CanalEnvio.LinkedIn, string enlace = Enlace, params AdjuntoEnvio[] adjuntos) =>
        ResumenEnvio.HashPortal(canal, enlace, adjuntos.Length == 0 ? [Cv, Carta] : adjuntos);

    [Fact]
    public void HashPortal_EsElSha256DelJsonCanonico_ConEsteTextoExacto()
    {
        const string json = """{"canal":"LinkedIn","enlace":"https://www.linkedin.com/jobs/view/1000000001","adjuntos":[{"documentoId":7,"nombre":"CV_Ana_NET.pdf","bytes":120000,"sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},{"documentoId":9,"nombre":"Carta_Inditec.pdf","bytes":50000,"sha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}]}""";

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))), HashPortal());
        Assert.Equal(HashPortal(), HashPortal(adjuntos: [Carta, Cv with { Sha256 = HashCv.ToUpperInvariant() }]));
    }

    [Fact]
    public void HashPortal_CambiaConElCanalElEnlaceOCualquierPdf_YNoEsElDeUnCorreo()
    {
        var hashes = new[]
        {
            HashPortal(),
            HashPortal(CanalEnvio.InfoJobs),
            HashPortal(CanalEnvio.WebEmpresa),
            HashPortal(enlace: Enlace + "/"),
            // La ruta de una URL distingue mayúsculas: no se normaliza.
            HashPortal(enlace: "https://www.linkedin.com/jobs/VIEW/1000000001"),
            HashPortal(adjuntos: [Cv]),
            HashPortal(adjuntos: [Cv with { Sha256 = new string('c', 64) }, Carta]),
            HashPortal(adjuntos: [Cv, Carta with { Bytes = 50_001 }]),
            Hash()
        };

        Assert.Equal(hashes.Length, hashes.Distinct().Count());
        Assert.All(hashes, h => Assert.True(ResumenEnvio.EsHash(h) && h == h.ToLowerInvariant()));
    }

    [Fact]
    public void HashPortal_PorCorreoSinEnlaceOConUnAdjuntoMal_LanzaArgumentException()
    {
        Assert.Throws<ArgumentException>(() => HashPortal(CanalEnvio.Correo));
        Assert.Throws<ArgumentException>(() => HashPortal((CanalEnvio)99));
        Assert.Throws<ArgumentException>(() => HashPortal(enlace: " "));
        Assert.Throws<ArgumentException>(() => HashPortal(adjuntos: [Cv, Cv with { Nombre = "Otro.pdf" }]));
        Assert.Throws<ArgumentException>(() => HashPortal(adjuntos: [Cv with { Sha256 = "x" }]));
    }
}
