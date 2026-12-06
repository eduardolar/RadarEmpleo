extern alias comprobador;

using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using comprobador::RadarEmpleo.ComprobarDatosPersonales;

namespace RadarEmpleo.Tests;

/// <summary>
/// El comprobador de datos personales (<c>tools/ComprobarDatosPersonales</c>) con los patrones reales de
/// <c>scripts/datos-personales</c>, sobre textos y repositorios git temporales. Todos los datos son inventados: teléfonos
/// 600 000 000, DNI con la letra bien pero de nadie y dominios que no existen. Sus textos exactos están en
/// <c>permitidos.json</c>.
/// </summary>
public sealed partial class ComprobarDatosPersonalesTests : IDisposable
{
    private const string Aviso = "Aviso: sin lista privada (DATOS_PERSONALES_PRIVADOS o --privados): solo se buscan los patrones genéricos.";
    private const string Telefono = "600 000 000";

    // Las direcciones de GitHub van partidas: el CI revisa el PR que las añadió con las reglas de su rama base, que aún no
    // aceptaban las de servicio.
    private const string ArrobaGitHub = "@github.com";

    private static readonly string ConfigReal = Path.Combine(AppContext.BaseDirectory, "datos-personales");
    private readonly string _temporal = Path.Combine(Path.GetTempPath(), $"radar-datos-personales-{Guid.NewGuid():N}");

    public ComprobarDatosPersonalesTests() => Directory.CreateDirectory(_temporal);

    public void Dispose()
    {
        // Git deja de solo lectura sus objetos: en Windows hay que quitárselo para poder borrar.
        foreach (var archivo in Directory.EnumerateFiles(_temporal, "*", SearchOption.AllDirectories))
            File.SetAttributes(archivo, FileAttributes.Normal);
        try { Directory.Delete(_temporal, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal */ }
    }

    private static string[] Buscar(string archivo, string texto, params string[] privados) =>
        [.. new Buscador(Configuracion.Cargar(ConfigReal), privados).Buscar(archivo, archivo, texto, binario: false).Select(h => h.ToString())];

    [Theory]
    [InlineData("Llama al 600 000 000.", "teléfono", "6** *** *00")]
    [InlineData("tel: +34 600000000", "teléfono", "+3* *******00")]
    [InlineData("0034-600-00-00-00", "teléfono", "0***-***-**-**-00")]
    [InlineData("fijo 91 000 00 00", "teléfono", "9* *** ** 00")]
    [InlineData("DNI 12345678Z", "DNI o NIE", "1******8Z")]
    [InlineData("dni: 00000000-t", "DNI o NIE", "0******0-t")]
    [InlineData("NIE X0000000T", "DNI o NIE", "X******0T")]
    [InlineData("ES00 0000 0000 0000 0000 0000", "IBAN", "E*** **** **** **** **** **00")]
    [InlineData("escribe a persona.inventada@correo.invent", "correo", "p******.*********@******.****nt")]
    [InlineData("Signed-off-by: Otro <otro" + ArrobaGitHub + ">", "correo", "o***@******.*om")]
    [InlineData("support" + ArrobaGitHub + ".invent", "correo", "s******@******.***.****nt")]
    [InlineData("DNI 12.345.678-Z", "DNI o NIE", "1*.***.**8-Z")]
    [InlineData("NIE X-0.000.000-T", "DNI o NIE", "X-*.***.**0-T")]
    [InlineData("móvil 600\u00A0000\u202F000", "teléfono", "6** *** *00")]
    [InlineData(@"C:\Users\PersonaInventada\Desktop", "ruta con usuario", @"C:\Users\P*************da")]
    [InlineData(@"está en C:\Users\PersonaInventada", "ruta con usuario", @"C:\Users\P*************da")]
    [InlineData("/c/Users/PersonaInventada/x", "ruta con usuario", "/c/Users/P*************da")]
    [InlineData("/mnt/c/Users/PersonaInventada", "ruta con usuario", "/mnt/c/Users/P*************da")]
    [InlineData("/home/personainventada/datos", "ruta con usuario", "/home/p*************da")]
    [InlineData("cd /home/personainventada", "ruta con usuario", "/home/p*************da")]
    // Los tokens van partidos para que el secret scanning de GitHub no los tome por claves reales.
    [InlineData("clave sk-" + "ant-api03-inventadoinventado", "token", "s*-***-*****-****************do")]
    [InlineData("ghp" + "_000000000000000000000000000000000000", "token", "g**_**********************************00")]
    [InlineData("AI" + "za00000000000000000000000000000000000", "token", "A************************************00")]
    [InlineData("id AKIA" + "0000000000000000", "token", "A*****************00")]
    [InlineData("-----BEGIN RSA PRIVATE " + "KEY-----", "clave privada", "-----B**** *** ******* *EY-----")]
    [InlineData("\"client_secret\": \"secreto-inventado-1\"", "secreto", "client_secret\": \"s******-********o-1\"")]
    [InlineData("CLIENT_SECRET=abc123inventado000x", "secreto", "CLIENT_SECRET=a****************0x")]
    [InlineData(@"está en Desktop\Curriculum\radar", "carpeta Curriculum", @"D******\********um")]
    [InlineData(@"%LOCALAPPDATA%\RadarEmpleo\radar.db", "BD real", @"%L***********%\***********\*****.db")]
    [InlineData("https://www.linkedin.com/in/persona-inventada", "LinkedIn", "linkedin.com/in/p******-*******da")]
    [InlineData("ClientId: 11111111-2222-3333-4444-555555555555", "ClientId", "ClientId: 1*******-****-****-****-**********55")]
    [InlineData("Authorization: Bearer abcdefgh12345678ijkl", "token", "Bearer a*****************kl")]
    [InlineData("token=eyJhbGciOiJub25lIn0.eyJzdWIiOiIxIn0", "token", "e******************.*************n0")]
    public void Detecta_CadaPatronYLoTapa(string texto, string tipo, string tapado) =>
        Assert.Equal([$"src/a.cs:1 · {tipo} · {tapado}"], Buscar("src/a.cs", texto));

    [Theory]
    [InlineData(@"C:\Users\<usuario>\Desktop")]
    [InlineData(@"%USERPROFILE%\Desktop")]
    [InlineData(@"C:\Users\Public\Documents")]
    [InlineData("/home/runner/work/radar")]
    [InlineData("DNI 12345678A")]
    [InlineData("NIE X0000000A")]
    [InlineData("persona@example.com, otra@correo.example.org, b@ejemplo.es, c@maquina.test, d@x.invalid")]
    [InlineData("import { Component } from '@angular/core'; rxjs@7.8.1")]
    [InlineData("Signed-off-by: dependabot[bot] <support" + ArrobaGitHub + ">")]
    [InlineData("Co-authored-by: dependabot[bot] <49699333+dependabot[bot]@users.noreply.github.com>, GitHub <noreply" + ArrobaGitHub + ">, SUPPORT" + ArrobaGitHub)]
    [InlineData("2026-11-25T10:00:00, versión 9.0.100, ticks 638700000000000000, id 6000000001, 0.600000000")]
    [InlineData("ClientId: 00000000-0000-0000-0000-000000000000")]
    [InlineData("Bearer authentication, \"Bearer \" + token")]
    [InlineData("\"integrity\": \"sha512-q83vEjBxZ/eyJhbGciOiJub25lIn0eyJzdWIiOiIxIn0abc+eyJhbGciOiJub25lIn0.eyJzdWIiOiIxIn0==\"")]
    [InlineData("eyJhbGciOiJub25lIn0 sin punto")]
    [InlineData("ClientSecret = opciones.Secreto; \"ClientSecret\": \"\", client_secret: <secreto>")]
    [InlineData("DNI 12.345.678-A")]
    public void NoDetecta_MarcadoresNiFalsosPositivos(string texto) => Assert.Empty(Buscar("src/a.cs", texto));

    [Fact]
    public void Patrones_LaDocumentacionDeConfiguracionPuedeCitarLaCarpeta()
    {
        Assert.Empty(Buscar("docs/planes/cerrados/F7-PLAN.md", @"Desktop\Curriculum"));
        Assert.Empty(Buscar("src/RadarEmpleo.Api/appsettings.Local.example.json", @"%LOCALAPPDATA%\RadarEmpleo\radar.db"));
        Assert.Equal([@"src/Opciones.cs:1 · carpeta Curriculum · D******\********um"], Buscar("src/Opciones.cs", @"Desktop\Curriculum"));
    }

    [Fact]
    public void Permitidos_SeCitanASiMismosSinDarPositivo()
    {
        const string Archivo = "scripts/datos-personales/permitidos.json";
        var config = Configuracion.Cargar(ConfigConPermitido("""
            { "archivo": "a.cs", "texto": "600 000 000", "motivo": "Inventado." },
            { "archivo": "a.cs", "texto": "C:\\Users\\PersonaInventada", "motivo": "Inventado." }
            """));
        var buscador = new Buscador(config, [], rutaPermitidos: Archivo);
        string[] Hallazgos(string archivo, string texto) => [.. buscador.Buscar(archivo, archivo, texto, false).Select(h => h.ToString())];

        // Solo en el permitidos.json en uso, y aunque esté escapado como en JSON.
        Assert.Empty(Hallazgos(Archivo, """{ "texto": "600 000 000" }, { "texto": "C:\\Users\\PersonaInventada" }"""));
        Assert.Equal([$"{Archivo}:1 · teléfono · 6** *** *01"], Hallazgos(Archivo, "600 000 001"));
        Assert.Equal(["otra/datos-personales/permitidos.json:1 · teléfono · 6** *** *00"], Hallazgos("otra/datos-personales/permitidos.json", Telefono));
    }

    [Fact]
    public void Arbol_ConLaConfiguracionDeFuera_ElPermitidosDelRepoSoloCitaLoQueEllaPermite()
    {
        // Como en el CI: la configuración de la rama base y el permitidos.json del PR, con una excepción nueva.
        var config = ConfigConPermitido("""{ "archivo": "a.cs", "texto": "600 000 000", "motivo": "Inventado." }""");
        var repo = Repo();
        Escribir(repo, Consola.PermitidosDelRepo, """{ "texto": "600 000 000" }, { "texto": "600 000 001" }""");
        Git(repo, "add", ".");
        var salida = new StringWriter();

        Assert.Equal(1, Consola.Ejecutar(["arbol", "--repo", repo, "--config", config], salida, null));
        Assert.Equal([Aviso, $"{Consola.PermitidosDelRepo}:1 · teléfono · 6** *** *01", "1 posibles datos personales."], Lineas(salida));
    }

    [Theory]
    [InlineData("12345678Z", true)]
    [InlineData("12345678z", true)]
    [InlineData("00000000-T", true)]
    [InlineData("Y0000000Z", true)]
    [InlineData("Z0000000M", true)]
    [InlineData("12345678A", false)]
    [InlineData("1234567Z", false)]
    public void DniValido_CompruebaLaLetra(string dni, bool valido) => Assert.Equal(valido, Buscador.DniValido(dni));

    [Theory]
    [InlineData(Telefono, "6** *** *00")]
    [InlineData("Ana", "***")]
    [InlineData("abcd", "****")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789abcdefghij", "a***************************************…")]
    public void Tapar_NuncaDejaElDatoEntero(string dato, string tapado) => Assert.Equal(tapado, Buscador.Tapar(dato));

    [Fact]
    public void ListaPrivada_SinTildesNiMayusculasYSoloPalabrasEnteras()
    {
        Assert.Equal(["cv.md:2 · lista privada"], Buscar("cv.md", "Hola\nFirma: JOSE INVENTADEZ.", "José Inventádez"));
        Assert.Empty(Buscar("cv.md", "joseinventadez y xjosé inventádez", "José Inventádez"));
    }

    [Fact]
    public void Entradas_UnaPorLineaSinVaciasNiComentariosNiCortas() =>
        Assert.Equal(["Persona Inventada", "Empresa Inventada"],
            Consola.Entradas("ab\r\n\n# comentario\n  Persona Inventada \r\nEmpresa Inventada"));

    [Fact]
    public void Excepcion_SoloEnEsosArchivosYConEseTextoExacto()
    {
        var buscador = new Buscador(Configuracion.Cargar(ConfigConPermitido("""{ "archivo": "tests/**/*.cs", "texto": "600 000 000", "motivo": "Inventado." }""")), []);
        string[] Hallazgos(string archivo, string texto) => [.. buscador.Buscar(archivo, archivo, texto, false).Select(h => h.ToString())];

        Assert.Empty(Hallazgos("tests/a/b.cs", Telefono));
        Assert.Equal(["src/b.cs:1 · teléfono · 6** *** *00"], Hallazgos("src/b.cs", Telefono));
        Assert.Equal(["tests/a/b.cs:1 · teléfono · 6** *** *01"], Hallazgos("tests/a/b.cs", "600 000 001"));
    }

    [Fact]
    public void Excepcion_SinMotivo_EsUnErrorQueNoCitaElTexto()
    {
        ConfigConPermitido("""{ "archivo": "README.md", "texto": "600 000 000", "motivo": " " }""");
        var salida = new StringWriter();

        var codigo = Consola.Ejecutar(["arbol", "--repo", _temporal, "--config", _temporal], salida, null);

        Assert.Equal(2, codigo);
        Assert.Equal("permitidos.json: la excepción 1 («README.md») no tiene motivo." + Environment.NewLine, salida.ToString());
    }

    [Fact]
    public void ConfiguracionReal_SeCargaYCadaExcepcionTieneMotivo()
    {
        var config = Configuracion.Cargar(ConfigReal);

        Assert.Equal(19, config.Patrones.Count);
        Assert.All(config.Permitidos, p => Assert.False(string.IsNullOrWhiteSpace(p.Permitido.Motivo)));
    }

    [Fact]
    public void Opciones_SinModoOConAlgoRaro_SaleCon2YElUso()
    {
        var salida = new StringWriter();

        Assert.Equal(2, Consola.Ejecutar(["--otra"], salida, null));
        Assert.Equal($"No se entiende «--otra».\n{Consola.Uso}{Environment.NewLine}", salida.ToString());
    }

    [Fact]
    public void Arbol_SoloLosArchivosDeGit_SinListaPrivadaAvisaYNuncaImprimeElDato()
    {
        var repo = Repo();
        Escribir(repo, "src/datos.txt", $"nada\nllamar al {Telefono}\n");
        Escribir(repo, "fuera-de-git.txt", "600 000 099");
        Git(repo, "add", "src/datos.txt");
        var salida = new StringWriter();

        var codigo = Consola.Ejecutar(["arbol", "--repo", repo, "--config", ConfigReal], salida, null);

        Assert.Equal(1, codigo);
        Assert.Equal([Aviso, "src/datos.txt:2 · teléfono · 6** *** *00", "1 posibles datos personales."], Lineas(salida));
        Assert.DoesNotContain(Telefono, salida.ToString());
    }

    [Fact]
    public void Arbol_Limpio_SaleCon0()
    {
        var repo = Repo();
        Escribir(repo, "README.md", "Escribe a persona@example.com");
        Git(repo, "add", ".");
        var salida = new StringWriter();

        Assert.Equal(0, Consola.Ejecutar(["arbol", "--repo", repo, "--config", ConfigReal], salida, null));
        Assert.Equal([Aviso, "Sin datos personales."], Lineas(salida));
    }

    [Fact]
    public void Carpeta_LeeDocxPdfImagenesYLaBd()
    {
        var carpeta = Path.Combine(_temporal, "salida");
        Directory.CreateDirectory(carpeta);
        // .docx: Word parte el teléfono en dos trozos y guarda al autor en docProps/core.xml.
        using (var zip = ZipFile.Open(Path.Combine(carpeta, "cv.docx"), ZipArchiveMode.Create))
        {
            Entrada(zip, "word/document.xml", "<w:document><w:body><w:p><w:r><w:t>600 000</w:t></w:r><w:r><w:t xml:space=\"preserve\"> 000</w:t></w:r></w:p></w:body></w:document>");
            Entrada(zip, "docProps/core.xml", "<cp:coreProperties><dc:creator>Persona Inventada</dc:creator></cp:coreProperties>");
        }
        // .pdf: el autor en los metadatos y el DNI dentro de un flujo FlateDecode.
        var flujo = new MemoryStream();
        using (var zlib = new ZLibStream(flujo, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write("BT (DNI 12345678Z) Tj ET"u8);
        File.WriteAllBytes(Path.Combine(carpeta, "carta.pdf"), [.. "%PDF-1.4\n1 0 obj << /Author (Persona Inventada) >> endobj\n2 0 obj << /Length 9 /Filter /FlateDecode >>\nstream\n"u8,
            .. flujo.ToArray(), .. "\nendstream\nendobj\n%%EOF"u8]);
        // PNG con un texto de metadatos (tEXt) y un correo en UTF-16; y una .db con NUL y texto UTF-8.
        File.WriteAllBytes(Path.Combine(carpeta, "foto.png"), [0x89, .. "PNG\r\n\u001a\n\0\0\0\u0010tEXtAuthor\0Persona Inventada"u8, 0, 0,
            .. Encoding.Unicode.GetBytes("persona.inventada@correo.invent")]);
        File.WriteAllBytes(Path.Combine(carpeta, "radar-demo.db"), [.. "SQLite format 3\0"u8, 0, 1, .. "ES00 0000 0000 0000 0000 0000"u8, 0]);

        var salida = new StringWriter();
        var codigo = Consola.Ejecutar(["carpeta", carpeta, "--repo", _temporal, "--config", ConfigReal], salida, "Persona Inventada");

        Assert.Equal(1, codigo);
        var lineas = Lineas(salida);
        Assert.Equal("6 posibles datos personales.", lineas[^1]);
        // El correo del PNG va en el mismo texto que la persona de la lista privada: sale solo como «lista privada».
        Assert.Equal(new[]
        {
            "carta.pdf:binario · DNI o NIE · 1******8Z",
            "carta.pdf:binario · lista privada",
            "cv.docx!docProps/core.xml:binario · lista privada",
            "cv.docx!word/document.xml:binario · teléfono · 6** *** *00",
            "foto.png:binario · lista privada",
            "radar-demo.db:binario · IBAN · E*** **** **** **** **** **00"
        }.Order(), lineas[..^1].Order());
    }

    [Fact]
    public void Historial_InformaDeLoQueHuboSinFallarNiTocarElRepo()
    {
        var repo = Repo();
        Escribir(repo, "src/datos.txt", $"nada\n{Telefono}\n");
        Git(repo, "add", ".");
        Git(repo, "commit", "-q", "-m", "Primero\n\nescribe a persona.inventada@correo.invent");
        var primero = Git(repo, "rev-parse", "--short", "HEAD").Trim();
        Escribir(repo, "src/datos.txt", "nada\n");
        Git(repo, "commit", "-q", "-am", "Quita el dato");
        var cabeza = Git(repo, "rev-parse", "HEAD");
        var salida = new StringWriter();

        var codigo = Consola.Ejecutar(["historial", "--repo", repo, "--config", ConfigReal], salida, null);

        Assert.Equal(0, codigo);
        Assert.Equal([Aviso, $"{primero}:(mensaje):3 · correo · p******.*********@******.****nt", $"{primero}:src/datos.txt:2 · teléfono · 6** *** *00",
            "2 posibles datos personales.", Consola.FinHistorial], Lineas(salida));
        Assert.Equal("", Git(repo, "status", "--porcelain"));
        Assert.Equal(cabeza, Git(repo, "rev-parse", "HEAD"));
    }

    /// <summary>Los patrones reales con esa única excepción, en la carpeta temporal.</summary>
    private string ConfigConPermitido(string permitido)
    {
        File.Copy(Path.Combine(ConfigReal, "patrones.json"), Path.Combine(_temporal, "patrones.json"), overwrite: true);
        File.WriteAllText(Path.Combine(_temporal, "permitidos.json"), $$"""{ "permitidos": [ {{permitido}} ] }""");
        return _temporal;
    }

    private string Repo()
    {
        var repo = Path.Combine(_temporal, "repo");
        Directory.CreateDirectory(repo);
        Git(repo, "init", "-q");
        return repo;
    }

    private static void Escribir(string repo, string relativa, string texto)
    {
        var ruta = Path.Combine(repo, relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, texto);
    }

    private static void Entrada(ZipArchive zip, string nombre, string xml)
    {
        using var escritor = new StreamWriter(zip.CreateEntry(nombre).Open());
        escritor.Write(xml);
    }

    private static string[] Lineas(StringWriter salida) => salida.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Git oculto, con un autor inventado y sin firmar y sin convertir los finales de línea.</summary>
    private static string Git(string repo, params string[] argumentos)
    {
        var inicio = new ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in (string[])["-c", "user.name=Prueba", "-c", "user.email=prueba@example.com", "-c", "commit.gpgsign=false",
                     "-c", "core.autocrlf=false", .. argumentos])
            inicio.ArgumentList.Add(a);
        using var proceso = Process.Start(inicio)!;
        try
        {
            var errores = proceso.StandardError.ReadToEndAsync();
            var salida = proceso.StandardOutput.ReadToEnd();
            Assert.True(proceso.WaitForExit(TimeSpan.FromMinutes(1)), "git no ha terminado");
            Assert.True(proceso.ExitCode == 0, $"git {argumentos[0]}: {errores.Result}");
            return salida;
        }
        finally
        {
            if (!proceso.HasExited) proceso.Kill(entireProcessTree: true);
        }
    }
}
