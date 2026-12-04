extern alias comprobador;

using System.IO.Compression;
using System.Text;
using comprobador::RadarEmpleo.ComprobarDatosPersonales;

namespace RadarEmpleo.Tests;

/// <summary>
/// Los binarios: zips por su firma (con zips dentro y sin imágenes), PDF con /DecodeParms, el texto de TJ, hexadecimal y
/// octal, los PDF que hay que revisar a mano, los punteros LFS y los blobs del historial. Solo datos inventados.
/// </summary>
public sealed partial class ComprobarDatosPersonalesTests
{
    private static byte[] ZipCon(params (string Nombre, byte[] Contenido)[] entradas)
    {
        var flujo = new MemoryStream();
        using (var zip = new ZipArchive(flujo, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (nombre, contenido) in entradas)
                using (var entrada = zip.CreateEntry(nombre).Open()) entrada.Write(contenido);
        return flujo.ToArray();
    }

    private static byte[] PdfCon(string diccionario, string contenido, string resto = "")
    {
        var flujo = new MemoryStream();
        using (var zlib = new ZLibStream(flujo, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(Encoding.Latin1.GetBytes(contenido));
        return [.. Encoding.Latin1.GetBytes($"%PDF-1.4\n{resto}1 0 obj\n{diccionario}\nstream\n"), .. flujo.ToArray(), .. "\nendstream\nendobj\n%%EOF"u8];
    }

    private (int Codigo, string[] Lineas) RevisarCarpeta(string? config = null, string? privados = null, params (string Nombre, byte[] Contenido)[] archivos)
    {
        var carpeta = Path.Combine(_temporal, "salida");
        Directory.CreateDirectory(carpeta);
        foreach (var (nombre, contenido) in archivos) File.WriteAllBytes(Path.Combine(carpeta, nombre), contenido);
        var salida = new StringWriter();
        var codigo = Consola.Ejecutar(["carpeta", carpeta, "--config", config ?? ConfigReal], salida, privados);
        return (codigo, Lineas(salida));
    }

    [Fact]
    public void Zip_PorSuFirmaYNoPorLaExtension_LeeTodoMenosLasImagenesYUnZipDentro()
    {
        var odt = ZipCon(
            ("content.xml", "<text:p><text:span>600 000</text:span> 000</text:p>"u8.ToArray()),
            ("Pictures/foto.png", "600 000 001"u8.ToArray()),
            ("anidado.zip", ZipCon(("dentro.txt", "escribe a persona.inventada@correo.invent"u8.ToArray()))));

        var (codigo, lineas) = RevisarCarpeta(archivos: ("notas.ODT", odt));

        Assert.Equal(1, codigo);
        Assert.Equal([Aviso, "notas.ODT!content.xml:binario · teléfono · 6** *** *00",
            "notas.ODT!anidado.zip!dentro.txt:binario · correo · p******.*********@******.****nt", "2 posibles datos personales."], lineas);
    }

    [Fact]
    public void Pdf_ConDecodeParms_LeeElFlujoPorElDiccionarioDelObjeto()
    {
        var pdf = PdfCon("<< /Filter /FlateDecode /DecodeParms << /Columns 4 >> /Length 99 >>", "BT (600 000 000) Tj ET");

        Assert.Equal([Aviso, "x.pdf:binario · teléfono · 6** *** *00", "1 posibles datos personales."], RevisarCarpeta(archivos: ("x.pdf", pdf)).Lineas);
    }

    [Fact]
    public void TextoPdf_UneTJHexadecimalYOctal() =>
        Assert.Equal("600 000 000 \n600 000 001 \n600 000 002 \nPersona Inventada \n",
            Lector.TextoPdf("BT [(600 0) -20 (00 000)] TJ ET BT <3630302030303020303031> Tj ET BT (\\066\\060\\060 000 002) Tj ET " +
                "BT [(Persona) -300 (Inventada)] TJ ET"));

    [Fact]
    public void Pdf_ConTextoQueNoSePuedeLeer_SeRevisaAMano_SalvoSiEstaPermitido()
    {
        var pdf = PdfCon("<< /Filter /FlateDecode >>", "BT <0012003400560078> Tj ET", "2 0 obj << /Type /Font /Encoding /Identity-H >> endobj\n");

        Assert.Equal([Aviso, $"x.pdf:binario · {Lector.AvisoPdf}", "1 posibles datos personales."], RevisarCarpeta(archivos: ("x.pdf", pdf)).Lineas);
        var config = ConfigConPermitido($$"""{ "archivo": "x.pdf", "texto": "{{Lector.AvisoPdf}}", "motivo": "PDF inventado, revisado a mano." }""");
        var (codigo, lineas) = RevisarCarpeta(config);
        Assert.Equal(0, codigo);
        Assert.Equal([Aviso, "Sin datos personales."], lineas);
    }

    [Fact]
    public void Pdf_ConFuentesYSinTexto_SeRevisaAMano() =>
        Assert.Contains(new TextoArchivo("y.pdf", "", true, Lector.AvisoPdf), Lector.Contenido("y.pdf", "%PDF-1.4\n1 0 obj << /Type /Font >> endobj"u8.ToArray()));

    [Fact]
    public void PunteroLfs_EsUnAviso() =>
        Assert.Contains(new TextoArchivo("modelo.bin", "", true, Lector.AvisoLfs),
            Lector.Contenido("modelo.bin", "version https://git-lfs.github.com/spec/v1\noid sha256:0000\nsize 12\n"u8.ToArray()));

    [Fact]
    public void Historial_LeeLosBlobsBinariosYLosQueNoSonUtf8_AunqueYaSeHayanBorrado()
    {
        var repo = Repo();
        File.WriteAllBytes(Path.Combine(repo, "foto.png"), [0x89, .. "PNG\r\n\u001a\n\0\0\0\u0010tEXtAuthor\0600 000 000"u8]);
        File.WriteAllBytes(Path.Combine(repo, "a.txt"), Encoding.Latin1.GetBytes("Firma: Persona Inventáda\n"));
        var primero = Commit(repo, "Uno");
        var foto = Git(repo, "rev-parse", "--short=7", $"{primero}:foto.png").Trim();
        var texto = Git(repo, "rev-parse", "--short=7", $"{primero}:a.txt").Trim();
        Git(repo, "rm", "-q", "foto.png", "a.txt");
        Git(repo, "commit", "-q", "-m", "Quita");
        var salida = new StringWriter();

        Assert.Equal(0, Consola.Ejecutar(["historial", "--repo", repo, "--config", ConfigReal], salida, Privado));
        Assert.Equal(new[] { $"{foto}:foto.png:binario · teléfono · 6** *** *00", $"{texto}:a.txt:1 · lista privada" }.Order(),
            Lineas(salida)[..^2].Order());
    }

    [Fact]
    public void Zip_UnaEntradaQueNoSePuedeAbrir_EsUnAvisoYSigueConLasDemas()
    {
        var zip = ZipCon(("a.txt", "nada"u8.ToArray()), ("b.txt", "600 000 000"u8.ToArray()));
        // La entrada «a.txt» pasa a decir que va con LZMA (método 14), que .NET no sabe abrir.
        CambiarMetodo(zip, [0x50, 0x4B, 3, 4], 8); // cabecera local
        CambiarMetodo(zip, [0x50, 0x4B, 1, 2], 10); // directorio central

        var (codigo, lineas) = RevisarCarpeta(archivos: ("x.zip", zip));

        Assert.Equal(1, codigo);
        Assert.Equal([Aviso, "x.zip!a.txt:binario · no se ha podido revisar entero", "x.zip!b.txt:binario · teléfono · 6** *** *00",
            "2 posibles datos personales."], lineas);

        static void CambiarMetodo(byte[] zip, ReadOnlySpan<byte> firma, int desplazamiento)
        {
            var inicio = zip.AsSpan().IndexOf(firma);
            zip[inicio + desplazamiento] = 14;
        }
    }

    [Fact]
    public void Zip_MasHondoDeLoQueSeAbre_EsUnAviso()
    {
        var hondo = ZipCon(("a.zip", ZipCon(("b.zip", ZipCon(("c.txt", "nada"u8.ToArray()))))));

        var (codigo, lineas) = RevisarCarpeta(archivos: ("x.zip", hondo));

        Assert.Equal(1, codigo);
        Assert.Equal([Aviso, "x.zip!a.zip!b.zip:binario · no se ha podido revisar entero", "1 posibles datos personales."], lineas);
    }

    [Fact]
    public void Zip_ElNombreDeUnaEntrada_SeBuscaYSaleTapado()
    {
        var zip = ZipCon(("fotos/600 000 000.png", [0x89, .. "PNG"u8]));

        var (codigo, lineas) = RevisarCarpeta(archivos: ("x.zip", zip));

        Assert.Equal(1, codigo);
        Assert.Equal([Aviso, "x.zip!fotos/6** *** *00.png:(nombre) · teléfono · 6** *** *00", "1 posibles datos personales."], lineas);
    }

    [Fact]
    public void Historial_UnTextoMarcadoComoBinarioQueLuegoSeRenombra_SeSigueLeyendo()
    {
        var repo = Repo();
        Escribir(repo, ".gitattributes", "*.dat -diff\n");
        Escribir(repo, "a.dat", "nada\n600 000 000\n");
        var primero = Commit(repo, "Uno");
        var blob = Git(repo, "rev-parse", "--short=7", $"{primero}:a.dat").Trim();
        Git(repo, "mv", "a.dat", "b.dat");
        Commit(repo, "Renombra");

        // El mismo blob, que rev-list ve primero con la ruta nueva.
        Assert.Equal([Aviso, $"{blob}:b.dat:2 · teléfono · 6** *** *00", "1 posibles datos personales.", Consola.FinHistorial], Historial(repo));
    }

    [Fact]
    public void Historial_UnTextoMarcadoComoBinarioQueSeRenombraConOtroCambio_LeeLosDosBlobs()
    {
        var repo = Repo();
        Escribir(repo, ".gitattributes", "*.dat -diff\n");
        Escribir(repo, "a.dat", "nada\n600 000 000\n");
        var primero = Commit(repo, "Uno");
        Git(repo, "mv", "a.dat", "b.dat");
        Escribir(repo, "b.dat", "nada\n600 000 000\notra línea\n");
        var segundo = Commit(repo, "Renombra y cambia");
        var viejo = Git(repo, "rev-parse", "--short=7", $"{primero}:a.dat").Trim();
        var nuevo = Git(repo, "rev-parse", "--short=7", $"{segundo}:b.dat").Trim();

        Assert.Equal(new[] { $"{viejo}:a.dat:2 · teléfono · 6** *** *00", $"{nuevo}:b.dat:2 · teléfono · 6** *** *00" }.Order(),
            Historial(repo)[1..^2].Order());
    }
}
