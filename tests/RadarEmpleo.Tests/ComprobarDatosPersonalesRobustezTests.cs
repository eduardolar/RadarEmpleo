extern alias comprobador;

using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using comprobador::RadarEmpleo.ComprobarDatosPersonales;
using GitComprobador = comprobador::RadarEmpleo.ComprobarDatosPersonales.Git;

namespace RadarEmpleo.Tests;

/// <summary>
/// El comprobador ante lo raro: emojis, espacios de todo tipo, archivos que no se pueden leer, bombas zip y PDF, errores y
/// esperas de git, y excepciones que lo taparían todo. Solo datos inventados.
/// </summary>
public sealed partial class ComprobarDatosPersonalesTests
{
    private const string Privado = "Persona Inventada";

    [Theory]
    [InlineData("Hola 😀 Persona Inventada 😀")]
    [InlineData("Persona\u00A0Inventada")]
    [InlineData("Persona\u202FInventada")]
    [InlineData("Persona\tInventada")]
    [InlineData("Persona    Inventada")]
    [InlineData("Per\u200Bsona Inventada")]
    [InlineData("ＰＥＲＳＯＮＡ Inventada")]
    public void ListaPrivada_ConEmojisYEspaciosRaros_LaEncuentraSinEnseñarNada(string texto) =>
        Assert.Equal(["a.md:1 · lista privada"], Buscar("a.md", texto, Privado));

    [Fact]
    public void ListaPrivada_PartidaEnDosLineas_SaleEnLaPrimera() =>
        Assert.Equal(["a.md:2 · lista privada"], Buscar("a.md", "nada\nFirma: Persona\r\nInventada\nfin", Privado));

    [Theory]
    [InlineData("87654321")]
    [InlineData("87.654.321")]
    [InlineData("número: 87 65 43 21")]
    [InlineData("(8765) 4321")]
    public void ListaPrivada_SoloCifras_SeComparaSinSeparadores(string texto) =>
        Assert.Equal(["a.md:1 · lista privada"], Buscar("a.md", texto, "8765-4321"));

    [Fact]
    public void ListaPrivada_ConUnaExcepcionQueLaTapa_EsUnError()
    {
        ConfigConPermitido("""{ "archivo": "README.md", "texto": "Firma de Persona Inventada", "motivo": "Inventado." }""");
        var salida = new StringWriter();

        Assert.Equal(2, Consola.Ejecutar(["arbol", "--repo", _temporal, "--config", _temporal], salida, "persona inventada"));
        Assert.Equal(Buscador.MensajePermitidoPrivado + Environment.NewLine, salida.ToString());
    }

    [Theory]
    [InlineData("**")]
    [InlineData("**/*")]
    [InlineData("*")]
    [InlineData("**/*.*")]
    [InlineData("**/*.cs")]
    [InlineData("**/*s")]
    [InlineData("*a*/**")]
    public void Excepcion_ConUnArchivoQueLoCubreTodo_EsUnError(string glob)
    {
        ConfigConPermitido($$"""{ "archivo": "{{glob}}", "texto": "x", "motivo": "Inventado." }""");

        var error = Assert.Throws<ErrorConfiguracion>(() => Configuracion.Cargar(_temporal));
        Assert.Equal("permitidos.json: la excepción 1 no nombra una carpeta o un archivo.", error.Message);
    }

    [Theory]
    [InlineData("README.md", false)]
    [InlineData(".gitignore", false)]
    [InlineData("docs/*.md", false)]
    [InlineData("**/appsettings*.json", false)]
    [InlineData("*.Tests.cs", false)]
    [InlineData("**/*.spec.ts", false)]
    [InlineData("**/*.json", true)]
    [InlineData("a/*.md", true)]
    [InlineData("?", true)]
    public void GlobAmplio_SoloSiNoNombraCarpetaNiArchivo(string glob, bool amplio) => Assert.Equal(amplio, Configuracion.GlobAmplio(glob));

    [Fact]
    public void Distinct_NoJuntaDatosDistintosQueSeTapanIgual()
    {
        var hallazgos = new Buscador(Configuracion.Cargar(ConfigReal), []).Buscar("a.bin", "a.bin", "600 000 100 y 600 000 200", binario: true).Distinct().ToList();

        Assert.Equal(["a.bin:binario · teléfono · 6** *** *00", "a.bin:binario · teléfono · 6** *** *00"], hallazgos.Select(h => h.ToString()));
    }

    // No-caracteres (los dos del final del plano básico, el principio y el final del bloque FDD0-FDEF y U+1FFFE, que va
    // en dos mitades) y mitades sueltas. FormKD lanza con los del plano básico. No van en InlineData: una mitad suelta no
    // se puede serializar.
    private static readonly string[] Raros = ["\uFFFE", "\uFFFF", "\uFDD0", "\uFDEF", "\uD83F\uDFFE", "\uD800", "\uDC00"];

    [Fact]
    public void Normalizar_ConNoCaracteresYMitadesSueltas_NoLanzaYLosNoCaracteresSonEspacios() =>
        Assert.Equal("a b c d \uD83F\uDFFEe\uD800f\uDC00g", Buscador.Normalizar("A\uFFFEB\uFFFFC\uFDD0\uFDEFD\uFDEF\uD83F\uDFFEE\uD800F\uDC00G").Texto);

    [Fact]
    public void ListaPrivada_JuntoANoCaracteresYMitadesSueltas_SeSigueEncontrando()
    {
        foreach (var raro in Raros)
        {
            Assert.Equal(["a.md:1 · lista privada"], Buscar("a.md", $"{raro}Persona Inventada{raro}", Privado));
            Assert.Equal(["a.md:2 · lista privada"], Buscar("a.md", $"{raro}\nPersona Inventada", Privado));
        }
    }

    [Fact]
    public void ListaPrivada_PartidaPorUnNoCaracter_SeSigueEncontrando() =>
        Assert.Equal(["a.md:1 · lista privada"], Buscar("a.md", "Persona\uFFFEInventada", Privado));

    [Fact]
    public void ListaPrivada_ConUnNoCaracterEnLaLista_NoLanzaYBuscaLoDemas() =>
        Assert.Equal(["a.md:1 · lista privada"], Buscar("a.md", "Persona Inventada", "\uFFFF", "Persona Inventada\uFFFE"));

    [Fact]
    public void Carpeta_UnArchivoConNoCaracteres_NoParaLaComprobacionYLoDemasSeComprueba()
    {
        var (codigo, lineas) = RevisarCarpeta(privados: Privado,
            archivos: [("a.cs", Encoding.UTF8.GetBytes("const string Raros = \"\uFFFE\uFFFF\";")), ("b.md", "Firma: Persona Inventada"u8.ToArray())]);

        Assert.Equal(1, codigo);
        Assert.Equal(["b.md:1 · lista privada", "1 posibles datos personales."], lineas);
    }

    [FactSinRoot]
    public void Carpeta_UnArchivoQueNoSePuedeLeer_SaleCon2SinLaRuta()
    {
        var carpeta = Path.Combine(_temporal, "salida");
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, "bloqueado.txt");
        File.WriteAllText(ruta, "nada");
        var salida = new StringWriter();
        int codigo;
        // En Windows, abierto sin compartir; en Linux, sin permiso de lectura.
        using (OperatingSystem.IsWindows() ? new FileStream(ruta, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(ruta, UnixFileMode.None);
            codigo = Consola.Ejecutar(["carpeta", carpeta, "--config", ConfigReal], salida, null);
        }

        Assert.Equal(2, codigo);
        Assert.Equal([Aviso, "No se puede revisar bloqueado.txt.", "Sin datos personales."], Lineas(salida));
        Assert.DoesNotContain(_temporal, salida.ToString());
    }

    [Fact]
    public void Office_ConUnaEntradaDemasiadoGrande_AvisaEnVezDeLeerla()
    {
        var zip = new MemoryStream();
        using (var archivo = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        using (var escritor = new StreamWriter(archivo.CreateEntry("word/document.xml").Open()))
            escritor.Write(new string('a', 5000));

        var textos = Lector.Contenido("x.docx", zip.ToArray(), tope: 1000);

        Assert.Equal([new TextoArchivo("x.docx!word/document.xml", "word/document.xml", true, Nombre: true),
            new TextoArchivo("x.docx!word/document.xml", "", true, Lector.AvisoIncompleto)], textos);
    }

    [Fact]
    public void Pdf_ConUnFlujoDemasiadoGrande_AvisaEnVezDeLeerlo()
    {
        var flujo = new MemoryStream();
        using (var zlib = new ZLibStream(flujo, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(new byte[5000]);
        byte[] pdf = [.. "%PDF-1.4\n1 0 obj << /Filter /FlateDecode >>\nstream\n"u8, .. flujo.ToArray(), .. "\nendstream\nendobj\n"u8];

        var textos = Lector.Contenido("x.pdf", pdf, tope: 1000);

        Assert.Contains(new TextoArchivo("x.pdf", "", true, Lector.AvisoIncompleto), textos);
    }

    [Fact]
    public void Cadenas_PorBloques_NoPartenUnDatoEntreDosBloques()
    {
        var bytes = new byte[(1 << 20) + 4000];
        // El primer bloque acaba en 1 MB + 512: el teléfono queda partido en él y entero en el segundo.
        "600 000 000"u8.CopyTo(bytes.AsSpan((1 << 20) + 507));

        var textos = Lector.Cadenas(new MemoryStream(bytes)).ToList();

        Assert.Equal(2, textos.Count);
        Assert.Contains(textos, t => t.Contains(Telefono));
    }

    [Fact]
    public void Git_SiFalla_TapaLasLineasDeStderrConDatos()
    {
        var repo = Repo();

        var error = Assert.Throws<ErrorConfiguracion>(() =>
            GitComprobador.Lineas(repo, ["cat-file", "-p", "ruta-600 000 000"], sensible: l => l.Contains(Telefono)).ToList());

        Assert.Equal($"git cat-file ha fallado (código 128): {GitComprobador.LineaTapada}", error.Message);
    }

    [Fact]
    public void Git_SiTardaDemasiado_LoCortaConTodoSuArbol()
    {
        var repo = Repo();
        var reloj = Stopwatch.StartNew();

        var error = Assert.Throws<ErrorConfiguracion>(() =>
            GitComprobador.Lineas(repo, ["-c", "alias.espera=!sleep 120", "espera"], tiempoMaximo: TimeSpan.FromSeconds(1)).ToList());

        Assert.Equal("git espera tarda demasiado: se ha cortado.", error.Message);
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(60), $"Ha tardado {reloj.Elapsed}: no se ha cortado a tiempo.");
    }

    [Fact]
    public void Telefonos_PegadosConBarra_SalenLosDos() =>
        Assert.Equal(["a.md:1 · teléfono · 6** *** *00", "a.md:1 · teléfono · 6** *** *01"], Buscar("a.md", "600 000 000/600 000 001"));

    [Fact]
    public void Arbol_NombresConEspaciosYEñe_SeLeenYElNombreTambienSeRevisaTapado()
    {
        var repo = Repo();
        Escribir(repo, "carpeta con ñ/año 2026.txt", Telefono);
        Escribir(repo, "datos/600 000 000.txt", "nada");
        Git(repo, "add", ".");
        var salida = new StringWriter();

        Assert.Equal(1, Consola.Ejecutar(["arbol", "--repo", repo, "--config", ConfigReal], salida, null));
        Assert.Equal([Aviso, "carpeta con ñ/año 2026.txt:1 · teléfono · 6** *** *00", "datos/6** *** *00.txt:(nombre) · teléfono · 6** *** *00",
            "2 posibles datos personales."], Lineas(salida));
    }

    [Fact]
    public void Carpeta_TextoEnLatin1_SeMiraTambienAsi()
    {
        var carpeta = Path.Combine(_temporal, "salida");
        Directory.CreateDirectory(carpeta);
        File.WriteAllBytes(Path.Combine(carpeta, "a.txt"), System.Text.Encoding.Latin1.GetBytes("nada\nFirma: Persona Inventáda"));
        var salida = new StringWriter();

        Assert.Equal(1, Consola.Ejecutar(["carpeta", carpeta, "--config", ConfigReal], salida, Privado));
        Assert.Equal(["a.txt:2 · lista privada", "1 posibles datos personales."], Lineas(salida));
    }
}
