using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>La foto de Curriculum antes y después de una tarea que puede escribir en ella. Todo en una carpeta temporal.</summary>
public sealed class FotoCurriculumTests : IDisposable
{
    private const string Informe = "rastreos/rastreo_2026-11-16.md";

    private static readonly DateTime Antiguo = new(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-tests-foto-{Guid.NewGuid():N}")).FullName;

    public FotoCurriculumTests()
    {
        Escribir("ofertas-enviadas.md", "# Registro\n");
        Escribir("perfil-busqueda.md", "# Perfil\n");
        Escribir("Candidaturas/Semana 1/CV_Ejemplo.pdf", "pdf");
        Escribir("rastreos/rastreo_2026-11-09.md", "# Rastreo del lunes\n");
        Escribir(".oculto", "oculto");
        File.SetAttributes(Ruta(".oculto"), FileAttributes.Hidden);
        Escribir("radar/candidaturas.md", "# Radar\n");
        Escribir("radar/.en-curso", "{}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal: ya lo limpiará el sistema */ }
    }

    private string Ruta(string relativa) => Path.Combine([_raiz, .. relativa.Split('/')]);

    /// <summary>Con una fecha antigua, para que no sea de los dudosos salvo que el test lo quiera.</summary>
    private void Escribir(string relativa, string texto, DateTime? fecha = null)
    {
        var ruta = Ruta(relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, texto);
        File.SetLastWriteTimeUtc(ruta, fecha ?? Antiguo);
    }

    private readonly EscriturasDeLaApp _escrituras = new();

    private FotoCurriculum Tomar(DateTime? ahoraDisco = null) =>
        FotoCurriculum.Tomar(_raiz, [Informe], _escrituras, ahoraDisco ?? Antiguo.AddDays(1));

    /// <summary>Como lo hace la app: apunta el hash de lo que va a escribir y después lo escribe.</summary>
    private void EscribirComoLaApp(string relativa, string texto)
    {
        _escrituras.Apuntar(relativa, EscriturasDeLaApp.Hash(Encoding.UTF8.GetBytes(texto)));
        Escribir(relativa, texto, DateTime.UtcNow);
    }

    [Fact]
    public void SinCambios_NoDevuelveNada()
    {
        var foto = Tomar();

        Assert.Empty(foto.Cambios());
    }

    [Fact]
    public void ConUnArchivoDeMasEnCandidaturas_LoNombra()
    {
        var foto = Tomar();
        Escribir("Candidaturas/Semana 1/Carta_De_Mas.docx", "carta");

        Assert.Equal(["Candidaturas/Semana 1/Carta_De_Mas.docx"], foto.Cambios());
    }

    [Fact]
    public void LoCambiadoLoBorradoYLoTocado_SalenTodosEnOrden()
    {
        var foto = Tomar();
        Escribir("Candidaturas/Semana 1/CV_Ejemplo.pdf", "pdf cambiado");
        File.Delete(Ruta("rastreos/rastreo_2026-11-09.md"));
        // Mismo tamaño y otra fecha: sin el hash de antes no se puede saber si es igual, así que cuenta.
        Escribir("ofertas-enviadas.md", "# Registro\n", Antiguo.AddMinutes(1));
        // Los ocultos también cuentan (en Windows no se puede crear encima de uno oculto: se añade).
        File.AppendAllText(Ruta(".oculto"), " y más");

        Assert.Equal([".oculto", "Candidaturas/Semana 1/CV_Ejemplo.pdf", "ofertas-enviadas.md", "rastreos/rastreo_2026-11-09.md"],
            foto.Cambios());
    }

    [Fact]
    public void ElInformePermitidoLosTemporalesDeRadarYLosBloqueosDeWord_NoCuentan()
    {
        var foto = Tomar();
        Escribir(Informe, "# Rastreo nuevo\n");
        // El exportador apunta el .md antes de escribir su temporal.
        _escrituras.Apuntar("radar/candidaturas.md", EscriturasDeLaApp.Hash("# Radar exportado\n"u8));
        Escribir($"radar/candidaturas.md.{Guid.NewGuid():N}.tmp", "a medias");
        Escribir("radar/.en-curso", "{\"otro\":1}");
        Escribir("Candidaturas/Semana 1/~$_Ejemplo.docx", "bloqueo de Word");
        Escribir("~$perfil.docx", "bloqueo de Word");

        Assert.Empty(foto.Cambios());
    }

    /// <summary>
    /// Lo que escribe la app mientras tanto (publicar una preparación, «Ya lo he corregido», el radar) no cuenta, pero solo
    /// con justo el contenido que apuntó: otro contenido en esa ruta (Claude colándolo) sí cuenta, igual que un .md del
    /// radar que la app no ha exportado.
    /// </summary>
    [Fact]
    public void LoQueEscribeLaAppDesdeLaFoto_SoloNoCuentaSiCasaSuContenido()
    {
        var foto = Tomar();
        EscribirComoLaApp("radar/candidaturas.md", "# Radar exportado otra vez\n");
        EscribirComoLaApp("Candidaturas/Semana 2/CV_Publicado.pdf", "pdf publicado");
        EscribirComoLaApp("Candidaturas/Semana 1/CV_Ejemplo.pdf", "pdf corregido");
        _escrituras.Apuntar("Candidaturas/Semana 2/Carta_Publicada.pdf", EscriturasDeLaApp.Hash("carta de la app"u8));
        Escribir("Candidaturas/Semana 2/Carta_Publicada.pdf", "otra carta", DateTime.UtcNow);
        Escribir("radar/envios.md", "# Envíos que no ha exportado la app\n");

        Assert.Equal(["Candidaturas/Semana 2/Carta_Publicada.pdf", "radar/envios.md"], foto.Cambios());
    }

    /// <summary>
    /// La foto se toma justo entre el primer apunte de un escritor y su escritura: el apunte de después (el que hacen los
    /// escritores cuando la escritura sale bien) es el que vale, y no cuenta como ajeno.
    /// </summary>
    [Fact]
    public void ApuntadoAntesDeLaFotoYEscritoDespues_ConElApunteDeDespues_NoCuenta()
    {
        const string ruta = "Candidaturas/Semana 2/CV_Publicado.pdf";
        var hash = EscriturasDeLaApp.Hash("pdf publicado"u8);
        _escrituras.Apuntar(ruta, hash);
        var foto = Tomar();
        Escribir(ruta, "pdf publicado", DateTime.UtcNow);
        _escrituras.Apuntar(ruta, hash);

        Assert.Empty(foto.Cambios());
    }

    /// <summary>
    /// El temporal con el que la app escribe una ruta suya («Ya lo he corregido»: «&lt;pdf&gt;.&lt;guid&gt;.tmp») no cuenta;
    /// el de una ruta que la app no ha apuntado, o con otra forma, sí.
    /// </summary>
    [Fact]
    public void ElTemporalDeUnaRutaDeLaApp_NoCuenta()
    {
        var guid = Guid.NewGuid().ToString("N");
        var foto = Tomar();
        EscribirComoLaApp("Candidaturas/Semana 1/CV_Ejemplo.pdf", "pdf corregido");
        Escribir($"Candidaturas/Semana 1/CV_Ejemplo.pdf.{guid}.tmp", "a medias");
        Escribir($"Candidaturas/Semana 1/Carta.pdf.{guid}.tmp", "no es de la app");
        Escribir("Candidaturas/Semana 1/CV_Ejemplo.pdf.tmp", "sin guid");

        Assert.Equal(["Candidaturas/Semana 1/CV_Ejemplo.pdf.tmp", $"Candidaturas/Semana 1/Carta.pdf.{guid}.tmp"], foto.Cambios());
    }

    /// <summary>
    /// Una exportación de <c>radar/envios.md</c> que sale bien y otra que apunta su hash pero falla al escribir (o que aún
    /// no ha movido su temporal): en el disco queda lo de la primera, que la app también apuntó, así que no cuenta.
    /// </summary>
    [Fact]
    public void UnaEscrituraQueFallaTrasOtraBuena_LoQueQuedaDeLaBuenaNoCuenta()
    {
        Escribir("radar/envios.md", "# Envíos antiguos\n");
        var foto = Tomar();
        EscribirComoLaApp("radar/envios.md", "nuevo1");
        _escrituras.Apuntar("radar/envios.md", EscriturasDeLaApp.Hash("nuevo1"u8));
        Assert.Empty(foto.Cambios());

        _escrituras.Apuntar("radar/envios.md", EscriturasDeLaApp.Hash("nuevo2"u8));

        Assert.Empty(foto.Cambios());
    }

    /// <summary>Lo que la app apuntó en esa ruta antes de la foto no vale, aunque después haya apuntado otra cosa.</summary>
    [Fact]
    public void UnContenidoApuntadoSoloAntesDeLaFoto_SiCuentaAunqueDespuesSeApunteOtro()
    {
        _escrituras.Apuntar("radar/envios.md", EscriturasDeLaApp.Hash("viejo"u8));
        var foto = Tomar();
        _escrituras.Apuntar("radar/envios.md", EscriturasDeLaApp.Hash("nuevo"u8));
        Escribir("radar/envios.md", "viejo", DateTime.UtcNow);

        Assert.Equal(["radar/envios.md"], foto.Cambios());
    }

    /// <summary>
    /// El temporal de una ruta que la app solo apuntó antes de la foto sí cuenta (no hay ninguna escritura suya en marcha
    /// que lo explique), también en <c>radar/</c>. Que desaparezca uno que ya estaba, en cambio, no mete nada: no cuenta.
    /// </summary>
    [Fact]
    public void ElTemporalDeUnaRutaApuntadaSoloAntesDeLaFoto_SiCuenta()
    {
        var guid = Guid.NewGuid().ToString("N");
        var otro = Guid.NewGuid().ToString("N");
        Escribir($"radar/candidaturas.md.{guid}.tmp", "temporal que ya estaba");
        _escrituras.Apuntar("radar/candidaturas.md", EscriturasDeLaApp.Hash("radar"u8));
        _escrituras.Apuntar("Candidaturas/Semana 1/CV_Ejemplo.pdf", EscriturasDeLaApp.Hash("pdf"u8));
        var foto = Tomar();
        Escribir($"Candidaturas/Semana 1/CV_Ejemplo.pdf.{guid}.tmp", "colado");
        Escribir($"radar/candidaturas.md.{otro}.tmp", "colado");
        Escribir($"radar/envios.md.{guid}.tmp", "colado");
        File.Delete(Ruta($"radar/candidaturas.md.{guid}.tmp"));

        Assert.Equal(new[]
            {
                $"Candidaturas/Semana 1/CV_Ejemplo.pdf.{guid}.tmp", $"radar/candidaturas.md.{otro}.tmp", $"radar/envios.md.{guid}.tmp"
            }.Order(StringComparer.Ordinal),
            foto.Cambios());
    }

    [Fact]
    public void LoApuntadoAntesDeLaFoto_SiCuenta()
    {
        _escrituras.Apuntar("Candidaturas/Semana 2/CV_Viejo.pdf", EscriturasDeLaApp.Hash("pdf"u8));
        var foto = Tomar();
        Escribir("Candidaturas/Semana 2/CV_Viejo.pdf", "pdf", DateTime.UtcNow);

        Assert.Equal(["Candidaturas/Semana 2/CV_Viejo.pdf"], foto.Cambios());
    }

    [Fact]
    public void FueraDelPrimerNivelDeRadarOConOtraExtension_SiCuenta()
    {
        var foto = Tomar();
        Escribir("radar/sub/candidaturas.md", "x");
        Escribir("radar/notas.txt", "x");
        Escribir("radar/candidaturas.md.tmp", "x");
        Escribir("rastreos/rastreo_2026-11-17.md", "otro informe");

        Assert.Equal(["radar/candidaturas.md.tmp", "radar/notas.txt", "radar/sub/candidaturas.md", "rastreos/rastreo_2026-11-17.md"],
            foto.Cambios());
    }

    /// <summary>
    /// Lo escrito justo al tomar la foto es dudoso: una reescritura podría dejar el mismo tamaño y la misma fecha, así que
    /// se compara por contenido. Lo antiguo no se lee: con el mismo tamaño y la misma fecha se da por igual.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConElMismoTamanoYLaMismaFecha_SoloLoDudosoSeComparaPorContenido(bool dudoso)
    {
        var fecha = new DateTime(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc);
        Escribir("Candidaturas/Semana 1/CV_Nuevo.docx", "antes", fecha);
        var foto = Tomar(dudoso ? fecha.AddSeconds(1) : fecha.AddMinutes(1));

        Escribir("Candidaturas/Semana 1/CV_Nuevo.docx", "AHORA", fecha);

        Assert.Equal(dudoso ? ["Candidaturas/Semana 1/CV_Nuevo.docx"] : [], foto.Cambios());
    }

    [Fact]
    public void SoloVigilaLasTareasQuePuedenEscribir_HoyElRastreo()
    {
        Assert.Equal([TareaAgente.Rastreo], DefinicionesTareas.Todas.Where(FotoCurriculum.Vigila).Select(d => d.Tarea));
        // Una con Write aunque trabaje en su carpeta de ejecución, también.
        Assert.True(FotoCurriculum.Vigila(DefinicionesTareas.Redactar with { Herramientas = "WebSearch, Edit" }));
        Assert.False(FotoCurriculum.Vigila(DefinicionesTareas.Redactar with { Herramientas = "WebSearch,WebFetch" }));
    }

    [Fact]
    public void LoPermitido_EsElInformeApuntadoDelRastreo()
    {
        Assert.Equal([Informe], FotoCurriculum.Permitidas(TareaAgente.Rastreo, """{"informe":"rastreo_2026-11-16.md"}"""));
        Assert.Empty(FotoCurriculum.Permitidas(TareaAgente.Rastreo, """{"informe":"../ofertas-enviadas.md"}"""));
        Assert.Empty(FotoCurriculum.Permitidas(TareaAgente.Rastreo, "{}"));
        Assert.Empty(FotoCurriculum.Permitidas(TareaAgente.Redactar, """{"informe":"rastreo_2026-11-16.md"}"""));
    }

    [Fact]
    public void Mensaje_NombraLasRutasRelativasYCuentaLasDemas()
    {
        Assert.Equal(
            "Mientras buscaba ha cambiado en tu carpeta Curriculum: «Candidaturas/Semana 1/x.docx». " +
            "Si lo has cambiado tú, no pasa nada; el informe no se ha aplicado por si acaso.",
            FotoCurriculum.Mensaje(["Candidaturas/Semana 1/x.docx"]));
        Assert.Equal(
            "Mientras buscaba ha cambiado en tu carpeta Curriculum: «a», «b», «c», «d», «e» y 2 archivos más. " +
            "Si lo has cambiado tú, no pasa nada; el informe no se ha aplicado por si acaso.",
            FotoCurriculum.Mensaje(["a", "b", "c", "d", "e", "f", "g"]));
        Assert.Equal(
            "Mientras buscaba ha cambiado en tu carpeta Curriculum: «a», «b», «c», «d», «e» y 1 archivo más. " +
            "Si lo has cambiado tú, no pasa nada; el informe no se ha aplicado por si acaso.",
            FotoCurriculum.Mensaje(["a", "b", "c", "d", "e", "f"]));
    }
}
