extern alias comprobador;

using System.Text;
using comprobador::RadarEmpleo.ComprobarDatosPersonales;

namespace RadarEmpleo.Tests;

/// <summary>
/// El árbol leído del índice de git (no de la copia de trabajo), el historial de un rango de commits, y lo que la salida
/// nunca puede contar de la lista privada. Solo datos inventados.
/// </summary>
public sealed partial class ComprobarDatosPersonalesTests
{
    private static string[] Arbol(string repo, out int codigo)
    {
        var salida = new StringWriter();
        codigo = Consola.Ejecutar(["arbol", "--repo", repo, "--config", ConfigReal], salida, null);
        return Lineas(salida);
    }

    [Fact]
    public void Arbol_ConWorkingTreeEncoding_LeeElBlobYNoLaCopiaDeTrabajo()
    {
        var repo = Repo();
        Escribir(repo, ".gitattributes", "*.txt working-tree-encoding=UTF-32LE\n");
        // En el disco va en UTF-32 (sus cifras no se leen como texto); en el blob, git lo guarda en UTF-8.
        File.WriteAllBytes(Path.Combine(repo, "datos.txt"), new UTF32Encoding(bigEndian: false, byteOrderMark: false).GetBytes($"tel {Telefono}\n"));
        Git(repo, "add", ".");

        Assert.Equal([Aviso, "datos.txt:1 · teléfono · 6** *** *00", "1 posibles datos personales."], Arbol(repo, out var codigo));
        Assert.Equal(1, codigo);
    }

    [Fact]
    public void Arbol_UnEnlaceSimbolico_RevisaSuDestino()
    {
        var repo = Repo();
        // El blob de un enlace (120000) es su destino. Se mete en el índice sin crear el enlace: igual en Windows y en Linux.
        Escribir(repo, "destino.tmp", "../fuera/12345678Z.txt");
        var blob = Git(repo, "hash-object", "-w", "destino.tmp").Trim();
        Git(repo, "update-index", "--add", "--cacheinfo", $"120000,{blob},enlace");

        Assert.Equal([Aviso, "enlace:1 · DNI o NIE · 1******8Z", "1 posibles datos personales."], Arbol(repo, out var codigo));
        Assert.Equal(1, codigo);
    }

    [Fact]
    public void Arbol_LoQueNoEstaEnElIndice_NoCuentaAunqueEsteEnElDisco()
    {
        var repo = Repo();
        Escribir(repo, "a.txt", "nada\n");
        Git(repo, "add", ".");
        Escribir(repo, "a.txt", $"{Telefono}\n");

        Assert.Equal([Aviso, "Sin datos personales."], Arbol(repo, out var codigo));
        Assert.Equal(0, codigo);
    }

    [Fact]
    public void HistorialRango_SoloLosCommitsDelRango_ConSusMensajes_YSaleCon1()
    {
        var repo = Repo();
        Escribir(repo, "antes.txt", $"{Telefono}\n");
        var base_ = Commit(repo, "Antes del rango: no cuenta");
        Escribir(repo, "a.txt", "nada\n600 000 001\n");
        var conDato = Commit(repo, "Añade un dato");
        Escribir(repo, "a.txt", "nada\n");
        Escribir(repo, "antes.txt", "nada\n");
        var cabeza = Commit(repo, "Lo quita\n\nescribe a persona.inventada@correo.invent");
        var salida = new StringWriter();

        var codigo = Consola.Ejecutar(["historial", "--rango", $"{base_}..{cabeza}", "--repo", repo, "--config", ConfigReal], salida, null);

        Assert.Equal(1, codigo);
        Assert.Equal([Aviso, $"{cabeza}:(mensaje):3 · correo · p******.*********@******.****nt", $"{conDato}:a.txt:2 · teléfono · 6** *** *01",
            "2 posibles datos personales."], Lineas(salida));
    }

    /// <summary>Un commit de Dependabot: su mensaje acaba con la firma de GitHub, que no es de nadie.</summary>
    [Fact]
    public void HistorialRango_LaFirmaDeDependabot_NoEsUnDatoPersonal_YSaleCon0()
    {
        var repo = Repo();
        Escribir(repo, "a.txt", "base\n");
        var base_ = Commit(repo, "Base");
        Escribir(repo, "Dockerfile", "FROM node:26-bookworm-slim\n");
        var cabeza = Commit(repo, "Bump node from 24-bookworm-slim to 26-bookworm-slim\n\nBumps node from 24-bookworm-slim to 26-bookworm-slim.\n\n" +
            "---\nupdated-dependencies:\n- dependency-name: node\n  dependency-version: 26-bookworm-slim\n...\n\n" +
            "Signed-off-by: dependabot[bot] <support" + ArrobaGitHub + ">\nCo-authored-by: dependabot[bot] <49699333+dependabot[bot]@users.noreply.github.com>\n" +
            "Committed-by: GitHub <noreply" + ArrobaGitHub + ">");
        var salida = new StringWriter();

        var codigo = Consola.Ejecutar(["historial", "--rango", $"{base_}..{cabeza}", "--repo", repo, "--config", ConfigReal], salida, null);

        Assert.Equal(0, codigo);
        Assert.Equal([Aviso, "Sin datos personales."], Lineas(salida));
    }

    /// <summary>Solo valen las direcciones de servicio de GitHub exactas: otra de @github.com o un correo normal siguen saliendo.</summary>
    [Fact]
    public void HistorialRango_OtraDireccionDeGitHubOUnCorreoNormal_Salen()
    {
        var repo = Repo();
        Escribir(repo, "a.txt", "base\n");
        var base_ = Commit(repo, "Base");
        Escribir(repo, "a.txt", "otro\n");
        var cabeza = Commit(repo, "Cambia a.txt\n\nSigned-off-by: Otro <otro" + ArrobaGitHub + ">\nSigned-off-by: Persona <persona.inventada@correo.invent>");
        var salida = new StringWriter();

        var codigo = Consola.Ejecutar(["historial", "--rango", $"{base_}..{cabeza}", "--repo", repo, "--config", ConfigReal], salida, null);

        Assert.Equal(1, codigo);
        Assert.Equal([Aviso, $"{cabeza}:(mensaje):3 · correo · o***@******.*om", $"{cabeza}:(mensaje):4 · correo · p******.*********@******.****nt",
            "2 posibles datos personales."], Lineas(salida));
    }

    [Theory]
    [InlineData("historial", "--all")]
    [InlineData("historial", "-p..HEAD")]
    [InlineData("historial", "a...b")]
    [InlineData("arbol", "a..b")]
    public void Rango_MalEscritoOSinHistorial_SaleCon2(string modo, string rango)
    {
        var salida = new StringWriter();

        Assert.Equal(2, Consola.Ejecutar([modo, "--rango", rango, "--repo", _temporal, "--config", ConfigReal], salida, null));
        Assert.StartsWith("«--rango» solo va con «historial» y es «<base>..<head>».", salida.ToString());
    }

    [Fact]
    public void ListaPrivada_ConUnPatronEnLaMismaLinea_SaleSoloComoListaPrivada()
    {
        // Sin las excepciones reales: «600 000 000» está permitido en estos tests y no puede estar a la vez en la lista.
        var buscador = new Buscador(Configuracion.Cargar(ConfigConPermitido("""{ "archivo": "a.cs", "texto": "nada", "motivo": "Inventado." }""")), ["+34 600000000"]);
        string[] Hallazgos(string texto) => [.. buscador.Buscar("a.md", "a.md", texto, binario: false).Select(h => h.ToString())];

        Assert.Equal(["a.md:1 · lista privada"], Hallazgos($"tel. +34 {Telefono}"));
        // En otra línea, el genérico sigue saliendo con su máscara.
        Assert.Equal(["a.md:1 · lista privada", "a.md:2 · teléfono · 6** *** *01"], Hallazgos($"{Telefono}\n600 000 001"));
    }

    [Fact]
    public void ListaPrivada_ConUnaExcepcionQueLaTapa_ElErrorNoDiceCual()
    {
        var config = Configuracion.Cargar(ConfigConPermitido("""
            { "archivo": "a.cs", "texto": "nada", "motivo": "Inventado." },
            { "archivo": "a.cs", "texto": "Persona Inventada", "motivo": "Inventado." }
            """));

        var error = Assert.Throws<ErrorConfiguracion>(() => new Buscador(config, ["persona inventada"]));

        Assert.Equal(Buscador.MensajePermitidoPrivado, error.Message);
    }

    [Fact]
    public void Permitidos_LaRutaEnUsoSeComparaExacta()
    {
        var config = Configuracion.Cargar(ConfigConPermitido("""{ "archivo": "a.cs", "texto": "600 000 000", "motivo": "Inventado." }"""));
        var buscador = new Buscador(config, [], rutaPermitidos: Consola.PermitidosDelRepo);

        Assert.Empty(buscador.Buscar(Consola.PermitidosDelRepo, "x", Telefono, binario: false));
        Assert.Equal(["X:1 · teléfono · 6** *** *00"],
            buscador.Buscar(Consola.PermitidosDelRepo.ToUpperInvariant(), "X", Telefono, binario: false).Select(h => h.ToString()));
    }
}
