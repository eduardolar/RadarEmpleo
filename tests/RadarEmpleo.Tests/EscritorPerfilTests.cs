using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="EscritorPerfil"/> y <see cref="CopiasPerfil"/>, siempre sobre una carpeta Curriculum y una carpeta de copias
/// temporales (nunca las de verdad). El reloj marca el 30/11/2026 a las 10:00 UTC y, para el bloqueo, todos los procesos
/// «arrancaron» una hora antes.
/// </summary>
public sealed class EscritorPerfilTests : IDisposable
{
    private const string Original = "# Perfil\n\n## Zona\n\nMálaga y alrededores, señor.\n";
    private const string Nuevo = "# Perfil\n\n## Zona\n\nMálaga, Cádiz o teletrabajo.\n";

    private static readonly UTF8Encoding Utf8SinBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly DateTime Ahora = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-escritor-{Guid.NewGuid():N}");
    private readonly string _carpeta;
    private readonly string _carpetaCopias;
    private readonly RutasCurriculum _rutas;
    private readonly RelojFijo _reloj = new(Ahora);
    private readonly BloqueoCompartido _bloqueo;
    private readonly RegistroEnMemoria<EscritorPerfil> _registro = new();
    private readonly EscritorPerfil _escritor;

    /// <summary>Los bloqueos que el escritor ha dado por caducados e intentado borrar (lo que decide la regla, no el disco).</summary>
    private readonly List<string> _caducadosBorrados = [];

    public EscritorPerfilTests()
    {
        _carpeta = Directory.CreateDirectory(Path.Combine(_raiz, "Curriculum")).FullName;
        _carpetaCopias = Path.Combine(_raiz, "datos", "copias", "perfil");
        _rutas = new RutasCurriculum(_carpeta);
        _bloqueo = new BloqueoCompartido(_rutas, NullLogger<BloqueoCompartido>.Instance, _ => _reloj.AhoraUtc.AddHours(-1));
        _escritor = Crear(_rutas, _carpetaCopias);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_raiz)) return;
        // Lo que un test haya dejado de solo lectura no impide borrar la carpeta.
        foreach (var archivo in new DirectoryInfo(_raiz).EnumerateFiles("*", SearchOption.AllDirectories))
            if (archivo.LinkTarget is null && archivo.IsReadOnly) archivo.IsReadOnly = false;
        Directory.Delete(_raiz, recursive: true);
    }

    /// <param name="releer">Cómo relee el escritor el perfil recién sustituido (null: del disco).</param>
    /// <param name="releerCopia">Cómo se relee la copia recién escrita (null: del disco).</param>
    private EscritorPerfil Crear(RutasCurriculum rutas, string carpetaCopias, Func<string, Task<byte[]>>? releer = null,
        Func<string, byte[]>? releerCopia = null) =>
        new(rutas, new BloqueoCompartido(rutas, NullLogger<BloqueoCompartido>.Instance, _ => _reloj.AhoraUtc.AddHours(-1),
                alBorrarCaducado: _caducadosBorrados.Add),
            new CopiasPerfil(new OpcionesEscritorPerfil(carpetaCopias), NullLogger<CopiasPerfil>.Instance, releerCopia), _reloj, _registro, releer);

    private string Perfil => _rutas.Perfil!;
    private string RutaBloqueo => _bloqueo.Ruta!;

    /// <summary>Escribe el perfil con esos bytes y devuelve su hash (lo que habría leído la pantalla).</summary>
    private string Sembrar(byte[] bytes)
    {
        File.WriteAllBytes(Perfil, bytes);
        return TextoCurriculum.Hash(bytes);
    }

    private string Sembrar(string texto = Original) => Sembrar(Utf8SinBom.GetBytes(texto));

    private string[] Copias() => Directory.Exists(_carpetaCopias)
        ? Directory.GetFiles(_carpetaCopias).Select(r => Path.GetFileName(r)!).Order(StringComparer.Ordinal).ToArray()
        : [];

    /// <summary>En la raíz de Curriculum solo está el perfil: ni temporales ni nada más.</summary>
    private void AssertSoloElPerfil() =>
        Assert.Equal([RutasCurriculum.ArchivoPerfil], Directory.GetFiles(_carpeta).Select(r => Path.GetFileName(r)!));

    private async Task AssertRechazaAsync(string mensaje, string hash, Func<string, string>? transformar = null, EscritorPerfil? escritor = null)
    {
        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => (escritor ?? _escritor).GuardarAsync(hash, transformar ?? (_ => Nuevo)));
        Assert.Equal(mensaje, error.Message);
    }

    // ---------------------------------------------------------------- guardar

    [Fact]
    public async Task Guardar_ConElHashLeido_SustituyeElArchivoYDevuelveElHashNuevo()
    {
        var hash = Sembrar();
        string? recibido = null;

        var guardado = await _escritor.GuardarAsync(hash, texto =>
        {
            recibido = texto;
            return Nuevo;
        });

        Assert.Equal(Original, recibido);
        Assert.Equal(Utf8SinBom.GetBytes(Nuevo), File.ReadAllBytes(Perfil));
        Assert.Equal(TextoCurriculum.Hash(Utf8SinBom.GetBytes(Nuevo)), guardado.Hash);
        Assert.Equal([guardado.Copia!], Copias());
        AssertSoloElPerfil();
        Assert.False(File.Exists(RutaBloqueo));
    }

    [Fact]
    public async Task Guardar_ConOtroHash_NoEscribeNiCopiaNiLlamaATransformar()
    {
        Sembrar();
        var llamado = false;

        await AssertRechazaAsync("El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.", TextoCurriculum.Hash([1, 2, 3]), _ =>
        {
            llamado = true;
            return Nuevo;
        });

        Assert.False(llamado);
        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
        Assert.False(File.Exists(RutaBloqueo));
    }

    [Fact]
    public async Task Guardar_SiElArchivoCambiaMientrasSePreparaElTexto_NoLoPisa()
    {
        var hash = Sembrar();
        const string deEduardo = "# Perfil\n\nLo acabo de cambiar a mano.\n";

        await AssertRechazaAsync(EscritorPerfil.MensajeCambiado, hash, _ =>
        {
            File.WriteAllText(Perfil, deEduardo, Utf8SinBom);
            return Nuevo;
        });

        Assert.Equal(deEduardo, File.ReadAllText(Perfil));
        AssertSoloElPerfil();
    }

    [Fact]
    public async Task Guardar_DosVecesConElMismoHash_LaSegundaSeRechaza()
    {
        var hash = Sembrar();

        var resultados = await Task.WhenAll(new[] { "uno\n", "dos\n" }.Select(async texto =>
        {
            try
            {
                await _escritor.GuardarAsync(hash, _ => texto);
                return texto;
            }
            catch (ReglaNegocioException error)
            {
                return error.Message;
            }
        }));

        var escrito = Assert.Single(resultados, r => r != EscritorPerfil.MensajeCambiado);
        Assert.Equal(escrito, File.ReadAllText(Perfil));
        Assert.Single(Copias());
        AssertSoloElPerfil();
    }

    [Fact]
    public async Task Guardar_SinNadaQueCambiar_NoEscribeNiCopia()
    {
        var hash = Sembrar();
        var modificado = Ahora.AddDays(-3);
        File.SetLastWriteTimeUtc(Perfil, modificado);

        var guardado = await _escritor.GuardarAsync(hash, texto => texto);

        Assert.Equal(new PerfilGuardado(hash, null), guardado);
        Assert.Equal(modificado, File.GetLastWriteTimeUtc(Perfil));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    [Fact]
    public async Task Guardar_SiTransformarFalla_SaleSuErrorYNoCambiaNada()
    {
        var hash = Sembrar();

        var error = await Assert.ThrowsAsync<ValidacionException>(() =>
            _escritor.GuardarAsync(hash, _ => throw new ValidacionException("La sección no vale.", "markdown")));

        Assert.Equal("La sección no vale.", error.Message);
        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
        Assert.False(File.Exists(RutaBloqueo));
        // El turno también se ha soltado: se puede guardar después.
        Assert.NotNull((await _escritor.GuardarAsync(hash, _ => Nuevo)).Copia);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t\n")]
    public async Task Guardar_SiQuedaVacio_SeRechaza(string vacio)
    {
        var hash = Sembrar();

        await AssertRechazaAsync("El perfil se quedaría vacío. No se ha guardado nada.", hash, _ => vacio);

        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    [Fact]
    public async Task Guardar_ConMasDeSesentaMilCaracteres_SeRechazaYConSesentaMilJustos_No()
    {
        var hash = Sembrar();

        await AssertRechazaAsync("El perfil pasaría de 60.000 caracteres. Acórtalo y vuelve a guardar; no se ha guardado nada.",
            hash, _ => new string('ñ', 60_001));
        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Empty(Copias());

        await _escritor.GuardarAsync(hash, _ => new string('ñ', 60_000));
        Assert.Equal(new string('ñ', 60_000), File.ReadAllText(Perfil));
    }

    [Fact]
    public async Task Guardar_ConMediaLetraSuelta_SeRechaza()
    {
        var hash = Sembrar();

        await AssertRechazaAsync(EscritorPerfil.MensajeCaracteresNoValidos, hash, _ => "Hola \uD83D suelto\n");

        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Empty(Copias());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Guardar_SinCarpetaConfigurada_Avisa(string? carpeta)
    {
        await AssertRechazaAsync(RutasCurriculum.MensajeSinCarpeta, "x", escritor: Crear(new RutasCurriculum(carpeta), _carpetaCopias));
    }

    [Fact]
    public async Task Guardar_SinPerfil_AvisaYNoLoCrea()
    {
        await AssertRechazaAsync(RutasCurriculum.MensajeSinPerfil, ILectorCurriculum.HashAusente);

        Assert.False(File.Exists(Perfil));
        Assert.Empty(Copias());
    }

    // ---------------------------------------------------------------- codificación

    [Fact]
    public async Task Guardar_ConBomYCrlf_LosConserva()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        var hash = Sembrar([.. bom, .. Utf8SinBom.GetBytes("# Perfil\r\n\r\nMálaga\r\n")]);
        string? recibido = null;

        await _escritor.GuardarAsync(hash, texto =>
        {
            recibido = texto;
            return texto.Replace("Málaga", "Cádiz y Málaga");
        });

        // A transformar le llega el texto con su BOM (sin quitar) y sus CRLF; al archivo vuelven los dos tal cual.
        Assert.Equal("\uFEFF# Perfil\r\n\r\nMálaga\r\n", recibido);
        Assert.Equal([.. bom, .. Utf8SinBom.GetBytes("# Perfil\r\n\r\nCádiz y Málaga\r\n")], File.ReadAllBytes(Perfil));
    }

    /// <summary>
    /// Con un BOM y con dos seguidos (un archivo guardado dos veces «con BOM» por programas distintos): cambiando solo el
    /// cuerpo de una sección, todos los bytes de fuera de ella salen idénticos, BOM incluidos.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Guardar_ConBomSimpleODoble_LosBytesDeFueraDeLaSeccionNoCambian(int boms)
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        var cabecera = Enumerable.Repeat(bom, boms).SelectMany(b => b).ToArray();
        var antes = Utf8SinBom.GetBytes("# Perfil\r\n\r\n## Zona\r\n\r\n");
        var despues = Utf8SinBom.GetBytes("\r\n## Sueldo\n\nMás de 30.000 €, señor.\r\n");
        var hash = Sembrar([.. cabecera, .. antes, .. Utf8SinBom.GetBytes("Málaga"), .. despues]);
        string? recibido = null;

        var guardado = await _escritor.GuardarAsync(hash, texto =>
        {
            recibido = texto;
            return texto.Replace("Málaga", "Cádiz o teletrabajo");
        });

        byte[] esperado = [.. cabecera, .. antes, .. Utf8SinBom.GetBytes("Cádiz o teletrabajo"), .. despues];
        var escrito = File.ReadAllBytes(Perfil);
        Assert.Equal(esperado, escrito);
        Assert.Equal(TextoCurriculum.Hash(esperado), guardado.Hash);
        // Por partes: lo de delante (con todos sus BOM) y lo de detrás de la sección.
        Assert.Equal([.. cabecera, .. antes], escrito[..(cabecera.Length + antes.Length)]);
        Assert.Equal(despues, escrito[^despues.Length..]);
        Assert.StartsWith(new string('\uFEFF', boms) + "# Perfil", recibido);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Guardar_ConBomSinCambiarNada_NoEscribe(int boms)
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        byte[] bytes = [.. Enumerable.Repeat(bom, boms).SelectMany(b => b), .. Utf8SinBom.GetBytes("# Perfil\r\n")];
        var hash = Sembrar(bytes);

        Assert.Equal(new PerfilGuardado(hash, null), await _escritor.GuardarAsync(hash, texto => texto));

        Assert.Equal(bytes, File.ReadAllBytes(Perfil));
        Assert.Empty(Copias());
    }

    [Fact]
    public async Task Guardar_SiTransformarPierdeElBomDelPrincipio_SeVuelveAPoner()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        var hash = Sembrar([.. bom, .. Utf8SinBom.GetBytes("viejo\n")]);

        await _escritor.GuardarAsync(hash, _ => "nuevo\n");

        Assert.Equal([.. bom, .. Utf8SinBom.GetBytes("nuevo\n")], File.ReadAllBytes(Perfil));
    }

    [Fact]
    public async Task Guardar_SiSoloQuedaElBom_CuentaComoVacio()
    {
        byte[] original = [0xEF, 0xBB, 0xBF, .. Utf8SinBom.GetBytes("viejo\n")];
        var hash = Sembrar(original);

        await AssertRechazaAsync(EscritorPerfil.MensajeVacio, hash, _ => "\uFEFF \r\n");

        Assert.Equal(original, File.ReadAllBytes(Perfil));
        Assert.Empty(Copias());
    }

    [Fact]
    public async Task Guardar_SinBomYConLf_NoAnadeBomNiCambiaLosSaltos()
    {
        var hash = Sembrar("uno\ndos\r\ntres");

        await _escritor.GuardarAsync(hash, texto => texto + "\ncuatro");

        Assert.Equal(Utf8SinBom.GetBytes("uno\ndos\r\ntres\ncuatro"), File.ReadAllBytes(Perfil));
    }

    public static TheoryData<byte[]> NoUtf8 => new()
    {
        // «Málaga» en Windows-1252: la «á» es un byte suelto.
        new byte[] { 0x4D, 0xE1, 0x6C, 0x61, 0x67, 0x61 },
        // UTF-16 con su BOM: el lector lo entiende, pero no se reescribe (cambiaría de codificación).
        new byte[] { 0xFF, 0xFE, 0x4D, 0x00, 0xE1, 0x00 },
        // BOM de UTF-8 y después un byte que no lo es.
        new byte[] { 0xEF, 0xBB, 0xBF, 0x4D, 0xE1 }
    };

    [Theory]
    [MemberData(nameof(NoUtf8))]
    public async Task Guardar_UnArchivoQueNoEsUtf8_NoLoToca(byte[] bytes)
    {
        var hash = Sembrar(bytes);
        var llamado = false;

        await AssertRechazaAsync(
            "El archivo del perfil está guardado en un formato que estropearía las tildes y las eñes, así que no se puede editar aquí. Pide al equipo /empleo que lo arregle.",
            hash, _ =>
            {
                llamado = true;
                return Nuevo;
            });

        Assert.False(llamado);
        Assert.Equal(bytes, File.ReadAllBytes(Perfil));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    // ---------------------------------------------------------------- archivos que no se sustituyen

    [Fact]
    public async Task Guardar_UnArchivoDeSoloLectura_NoLoToca()
    {
        var hash = Sembrar();
        File.SetAttributes(Perfil, File.GetAttributes(Perfil) | FileAttributes.ReadOnly);

        await AssertRechazaAsync(
            "perfil-busqueda.md está marcado como de solo lectura y la app no lo puede guardar. Quítale esa marca (en las propiedades del archivo) y vuelve a intentarlo.",
            hash);

        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.True(File.GetAttributes(Perfil).HasFlag(FileAttributes.ReadOnly));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    [FactConEnlacesSimbolicos]
    public async Task Guardar_SiElPerfilEsUnEnlaceSimbolico_NoTocaNiElEnlaceNiSuDestino()
    {
        var destino = Path.Combine(_raiz, "perfil-de-verdad.md");
        File.WriteAllText(destino, Original, Utf8SinBom);
        File.CreateSymbolicLink(Perfil, destino);
        var hash = TextoCurriculum.Hash(Utf8SinBom.GetBytes(Original));

        await AssertRechazaAsync(
            "perfil-busqueda.md es un enlace a otro archivo (o tiene más de un nombre en el disco) y la app no lo toca. Cámbialo a mano.", hash);

        Assert.Equal(Original, File.ReadAllText(destino));
        Assert.Equal(destino, new FileInfo(Perfil).LinkTarget);
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    [FactSoloWindows("los enlaces duros se crean con mklink y se detectan con la API de Windows")]
    public async Task Guardar_SiElPerfilTieneOtroNombreEnElDisco_NoLoToca()
    {
        var hash = Sembrar();
        var otroNombre = Path.Combine(_raiz, "otro-nombre.md");
        RutaSeguraTests.Mklink("/H", otroNombre, Perfil);

        await AssertRechazaAsync(EscritorPerfil.MensajeEnlace, hash);

        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Equal(Original, File.ReadAllText(otroNombre));
        Assert.Equal(2u, IdentidadArchivo.Leer(Perfil)!.Enlaces);
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    [FactSoloWindows("en otros sistemas un archivo abierto se puede sustituir igual")]
    public async Task Guardar_SiOtroProgramaLoTieneAbiertoSinDejarSustituirlo_NoCambiaNadaYLaCopiaYaEstaHecha()
    {
        var hash = Sembrar();

        await using (new FileStream(Perfil, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await AssertRechazaAsync(
                "No se ha podido guardar el perfil: puede que esté abierto en otro programa. No se ha cambiado nada; vuelve a intentarlo en un momento.",
                hash);
        }

        // La copia se hace ANTES de tocar el archivo: aquí no se ha llegado a sustituir y ya está, con lo que había.
        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Equal(Original, File.ReadAllText(Path.Combine(_carpetaCopias, Assert.Single(Copias()))));
        AssertSoloElPerfil();
        // Cerrado el otro programa, se guarda con el mismo hash.
        await _escritor.GuardarAsync(hash, _ => Nuevo);
        Assert.Equal(Nuevo, File.ReadAllText(Perfil));
    }

    // ---------------------------------------------------------------- copias

    [Fact]
    public async Task Guardar_DejaAntesUnaCopiaExactaDelOriginal()
    {
        byte[] original = [0xEF, 0xBB, 0xBF, .. Utf8SinBom.GetBytes("Con BOM, CRLF\r\ny eñes\r\n")];
        var hash = Sembrar(original);

        var guardado = await _escritor.GuardarAsync(hash, _ => Nuevo);

        var copia = Assert.Single(Copias());
        var bytesCopia = File.ReadAllBytes(Path.Combine(_carpetaCopias, copia));
        Assert.Equal($"perfil-busqueda_20261130T100000000Z_{hash[..8]}.md", copia);
        Assert.Equal(copia, guardado.Copia);
        Assert.Equal(original, bytesCopia);
        Assert.Equal(Utf8SinBom.GetBytes(Nuevo).Length + 3, new FileInfo(Perfil).Length);
    }

    [Fact]
    public async Task Guardar_SiLaCopiaFalla_NoEscribeNada()
    {
        var hash = Sembrar();
        // Donde tendría que ir la carpeta de las copias hay un archivo: no se puede crear.
        Directory.CreateDirectory(Path.GetDirectoryName(_carpetaCopias)!);
        File.WriteAllText(_carpetaCopias, "no soy una carpeta");

        await AssertRechazaAsync(
            "No se ha podido hacer la copia de seguridad del perfil, así que no se ha guardado nada. Vuelve a intentarlo en un momento.", hash);

        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Equal("no soy una carpeta", File.ReadAllText(_carpetaCopias));
        AssertSoloElPerfil();
        Assert.False(File.Exists(RutaBloqueo));
    }

    [Fact]
    public async Task Guardar_MasDeTreintaVeces_QuedanLasTreintaUltimasCopiasYNoSeBorraNadaMas()
    {
        var hash = Sembrar("version 0\n");
        Directory.CreateDirectory(_carpetaCopias);
        // Lo que no es una copia de la app no se toca, aunque se parezca y sea lo más antiguo.
        var ajenos = new[] { "notas.md", "perfil-busqueda_a-mano.md", "perfil-busqueda_20200101T000000000Z_0123abcd.md.bak" };
        foreach (var ajeno in ajenos) File.WriteAllText(Path.Combine(_carpetaCopias, ajeno), "ajeno");

        var hashes = new List<string>();
        for (var version = 1; version <= 33; version++)
        {
            hashes.Add(hash);
            var texto = $"version {version}\n";
            hash = (await _escritor.GuardarAsync(hash, _ => texto)).Hash;
            _reloj.Avanzar(TimeSpan.FromSeconds(1));
        }

        var copias = Copias().Except(ajenos).ToArray();
        Assert.Equal(CopiasPerfil.Maximo, copias.Length);
        // Las copias son de las versiones 0 a 32; quedan las 30 últimas (3 a 32), cada una con su contenido.
        Assert.Equal(
            Enumerable.Range(3, 30).Select(v => $"perfil-busqueda_{Ahora.AddSeconds(v):yyyyMMdd'T'HHmmssfff'Z'}_{hashes[v][..8]}.md"),
            copias);
        Assert.Equal("version 3\n", File.ReadAllText(Path.Combine(_carpetaCopias, copias[0])));
        Assert.Equal("version 32\n", File.ReadAllText(Path.Combine(_carpetaCopias, copias[^1])));
        Assert.All(ajenos, a => Assert.Equal("ajeno", File.ReadAllText(Path.Combine(_carpetaCopias, a))));
        Assert.Equal("version 33\n", File.ReadAllText(Perfil));
    }

    [Fact]
    public void Copias_DosEnElMismoMilisegundoConElMismoContenido_NoSePisan()
    {
        var copias = new CopiasPerfil(new OpcionesEscritorPerfil(_carpetaCopias), NullLogger<CopiasPerfil>.Instance);
        var bytes = Utf8SinBom.GetBytes(Original);
        var hash = TextoCurriculum.Hash(bytes);

        var primera = copias.Guardar(bytes, hash, Ahora);
        var segunda = copias.Guardar(bytes, hash, Ahora);

        Assert.Equal($"perfil-busqueda_20261130T100000000Z_{hash[..8]}.md", primera);
        Assert.Equal($"perfil-busqueda_20261130T100000000Z_{hash[..8]}_2.md", segunda);
        Assert.Equal([primera, segunda], Copias());
    }

    [Fact]
    public void Copias_SiElRelojVaHaciaAtras_LaRecienHechaNoSeBorra()
    {
        var copias = new CopiasPerfil(new OpcionesEscritorPerfil(_carpetaCopias), NullLogger<CopiasPerfil>.Instance);
        for (var i = 0; i < CopiasPerfil.Maximo; i++)
        {
            var bytes = Utf8SinBom.GetBytes($"version {i}\n");
            copias.Guardar(bytes, TextoCurriculum.Hash(bytes), Ahora.AddMinutes(i));
        }
        var atrasada = Utf8SinBom.GetBytes("con el reloj atrasado\n");

        var nombre = copias.Guardar(atrasada, TextoCurriculum.Hash(atrasada), Ahora.AddYears(-1));

        var quedan = Copias();
        Assert.Equal(CopiasPerfil.Maximo, quedan.Length);
        Assert.Equal(nombre, quedan[0]);
        // Se ha ido la más antigua de las otras.
        Assert.DoesNotContain(quedan, c => c.StartsWith("perfil-busqueda_20261130T100000000Z_", StringComparison.Ordinal));
    }

    [Fact]
    public void Copias_LaRotacionVaPorLaFechaDelArchivoYNoPorElNombre()
    {
        var copias = new CopiasPerfil(new OpcionesEscritorPerfil(_carpetaCopias), NullLogger<CopiasPerfil>.Instance);
        var nombres = new List<string>();
        for (var i = 0; i < CopiasPerfil.Maximo; i++)
        {
            var bytes = Utf8SinBom.GetBytes($"version {i}\n");
            nombres.Add(copias.Guardar(bytes, TextoCurriculum.Hash(bytes), Ahora.AddMinutes(i)));
            // La fecha del disco, al revés que la del nombre: la del nombre más nuevo es la más antigua de verdad.
            File.SetLastWriteTimeUtc(Path.Combine(_carpetaCopias, nombres[i]), Ahora.AddDays(-1).AddMinutes(-i));
        }
        var nueva = Utf8SinBom.GetBytes("la que hace 31\n");

        var recien = copias.Guardar(nueva, TextoCurriculum.Hash(nueva), Ahora.AddHours(1));

        // Se va la de fecha de disco más antigua (la del último nombre), no la del primer nombre.
        Assert.Equal(nombres.Take(CopiasPerfil.Maximo - 1).Append(recien).Order(StringComparer.Ordinal), Copias());
    }

    [Fact]
    public void Copias_ConLaMismaFechaDeArchivo_DesempataElNombre()
    {
        var copias = new CopiasPerfil(new OpcionesEscritorPerfil(_carpetaCopias), NullLogger<CopiasPerfil>.Instance);
        var nombres = new List<string>();
        for (var i = 0; i < CopiasPerfil.Maximo; i++)
        {
            var bytes = Utf8SinBom.GetBytes($"version {i}\n");
            nombres.Add(copias.Guardar(bytes, TextoCurriculum.Hash(bytes), Ahora.AddMinutes(i)));
            File.SetLastWriteTimeUtc(Path.Combine(_carpetaCopias, nombres[i]), Ahora.AddDays(-1));
        }
        var nueva = Utf8SinBom.GetBytes("la que hace 31\n");

        var recien = copias.Guardar(nueva, TextoCurriculum.Hash(nueva), Ahora.AddHours(1));

        Assert.Equal(nombres.Skip(1).Append(recien).Order(StringComparer.Ordinal), Copias());
    }

    public static TheoryData<string> FallosAlComprobarLaCopia => new() { "distinta", "IOException", "UnauthorizedAccessException" };

    /// <summary>La copia se escribe pero al comprobarla no vale (se lee distinta o no se deja leer): no se queda en la carpeta.</summary>
    [Theory]
    [MemberData(nameof(FallosAlComprobarLaCopia))]
    public void Copias_SiNoSeTerminaDeComprobar_SeBorraYNoCuentaEnLaRotacion(string fallo)
    {
        var buenas = new CopiasPerfil(new OpcionesEscritorPerfil(_carpetaCopias), NullLogger<CopiasPerfil>.Instance);
        var anterior = Utf8SinBom.GetBytes("una copia anterior, entera\n");
        var nombreAnterior = buenas.Guardar(anterior, TextoCurriculum.Hash(anterior), Ahora.AddDays(-1));
        var copias = new CopiasPerfil(new OpcionesEscritorPerfil(_carpetaCopias), NullLogger<CopiasPerfil>.Instance, ruta => fallo switch
        {
            // El disco devuelve la mitad de lo escrito.
            "distinta" => File.ReadAllBytes(ruta)[..5],
            "IOException" => throw new IOException("de prueba"),
            _ => throw new UnauthorizedAccessException("de prueba")
        });
        var bytes = Utf8SinBom.GetBytes(Original);

        var error = Record.Exception(() => copias.Guardar(bytes, TextoCurriculum.Hash(bytes), Ahora));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().Name);
        Assert.Equal([nombreAnterior], Copias());
    }

    [Fact]
    public async Task Guardar_SiLaCopiaNoSePuedeComprobar_NoEscribeNiDejaLaCopiaAMedias()
    {
        var hash = Sembrar();
        var escritor = Crear(_rutas, _carpetaCopias, releerCopia: _ => [1, 2, 3]);

        await AssertRechazaAsync(EscritorPerfil.MensajeSinCopia, hash, escritor: escritor);

        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    // ---------------------------------------------------------------- comprobación después de sustituir

    [Fact]
    public async Task Guardar_SiDespuesNoSeDejaLeer_EstaGuardadoYLoDiceSinLanzar()
    {
        var hash = Sembrar();
        var intentos = 0;
        var escritor = Crear(_rutas, _carpetaCopias, releer: _ =>
        {
            intentos++;
            throw new ReglaNegocioException("No se ha podido leer perfil-busqueda.md. Vuelve a intentarlo en un momento.");
        });

        var guardado = await escritor.GuardarAsync(hash, _ => Nuevo);

        // No es «no se ha guardado»: el archivo ya es el nuevo y la copia del anterior está hecha.
        var copia = Assert.Single(Copias());
        Assert.Equal(new PerfilGuardado(TextoCurriculum.Hash(Utf8SinBom.GetBytes(Nuevo)), copia, ComprobacionPerfil.NoSeDejaLeer), guardado);
        Assert.False(guardado.Comprobado);
        Assert.Equal(EscritorPerfil.IntentosReleer, intentos);
        Assert.Equal(Nuevo, File.ReadAllText(Perfil));
        Assert.Equal(Original, File.ReadAllText(Path.Combine(_carpetaCopias, copia)));
        AssertSoloElPerfil();
        Assert.False(File.Exists(RutaBloqueo));
        Assert.Equal(
            [$"Perfil guardado, pero no se deja leer para comprobarlo: antes {hash}, escrito {guardado.Hash}, copia {copia}."],
            _registro.Mensajes);
        Assert.Equal(
            $"Se ha guardado el perfil, pero no se ha podido volver a leer para comprobarlo: puede que esté abierto en otro programa. Lo que había antes de guardar está en la copia {copia} (carpeta de copias del perfil).",
            EscritorPerfil.MensajeGuardadoSinPoderLeerlo(copia));
    }

    [Fact]
    public async Task Guardar_SiLaRelecturaFallaUnaVezYLuegoSeDeja_QuedaComprobado()
    {
        var hash = Sembrar();
        var intentos = 0;
        var escritor = Crear(_rutas, _carpetaCopias, releer: ruta =>
            ++intentos == 1 ? throw new IOException("de prueba") : Task.FromResult(File.ReadAllBytes(ruta)));

        var guardado = await escritor.GuardarAsync(hash, _ => Nuevo);

        Assert.Equal(new PerfilGuardado(TextoCurriculum.Hash(Utf8SinBom.GetBytes(Nuevo)), Assert.Single(Copias())), guardado);
        Assert.True(guardado.Comprobado);
        Assert.Equal(2, intentos);
    }

    [Fact]
    public async Task Guardar_SiDespuesSeLeeOtraCosa_EstaGuardadoPeroDiceQueEsDistintoConElHashDeLoQueHay()
    {
        var hash = Sembrar();
        var deOtro = Utf8SinBom.GetBytes("# Perfil\n\nOtro programa lo ha cambiado justo después.\n");
        var intentos = 0;
        var escritor = Crear(_rutas, _carpetaCopias, releer: _ =>
        {
            intentos++;
            return Task.FromResult(deOtro);
        });

        var guardado = await escritor.GuardarAsync(hash, _ => Nuevo);

        var copia = Assert.Single(Copias());
        var hashEscrito = TextoCurriculum.Hash(Utf8SinBom.GetBytes(Nuevo));
        Assert.Equal(new PerfilGuardado(TextoCurriculum.Hash(deOtro), copia, ComprobacionPerfil.Distinto), guardado);
        Assert.False(guardado.Comprobado);
        // Leerlo distinto no es un fallo de lectura: no se reintenta.
        Assert.Equal(1, intentos);
        Assert.Equal(
            [$"Perfil guardado, pero al leerlo es otro: antes {hash}, escrito {hashEscrito}, leído {guardado.Hash}, copia {copia}."],
            _registro.Mensajes);
        Assert.Equal(
            $"Se ha guardado, pero otro programa ha cambiado el perfil justo después y puede que tu cambio ya no esté. Revisa la sección; si falta, escríbelo otra vez. Lo que había antes de guardar está en la copia {copia} (carpeta de copias del perfil).",
            EscritorPerfil.MensajeGuardadoPeroCambiado(copia));
    }

    [Theory]
    [InlineData("")]
    [InlineData("copias")]
    public void Copias_SinUnaRutaCompleta_NoSeCrean(string carpeta)
    {
        Assert.Throws<ArgumentException>(() => new CopiasPerfil(new OpcionesEscritorPerfil(carpeta), NullLogger<CopiasPerfil>.Instance));
    }

    // ---------------------------------------------------------------- bloqueo compartido

    [Fact]
    public async Task Guardar_MientrasOtroTieneElBloqueo_SeRechazaSinLeerNada()
    {
        var hash = Sembrar();
        Directory.CreateDirectory(_rutas.CarpetaRadar!);
        var ajeno = BloqueoEjecucion.Serializar(new BloqueoLeido(1, BloqueoEjecucion.QuienTareaLunes, "Rastreo", null, 4321,
            _reloj.AhoraUtc.AddMinutes(-5), _reloj.AhoraUtc.AddMinutes(40), true));
        File.WriteAllText(RutaBloqueo, ajeno, Utf8SinBom);
        File.SetLastWriteTimeUtc(RutaBloqueo, _reloj.AhoraUtc.AddMinutes(-5));
        var llamado = false;

        await AssertRechazaAsync("El equipo /empleo está usando tu perfil ahora mismo. Espera a que termine (suele tardar unos minutos) y pulsa «Guardar» otra vez. No cierres esta página o perderás lo escrito.", hash, _ =>
        {
            llamado = true;
            return Nuevo;
        });

        Assert.False(llamado);
        Assert.Equal(Original, File.ReadAllText(Perfil));
        Assert.Equal(ajeno, File.ReadAllText(RutaBloqueo));
        Assert.Empty(Copias());
        AssertSoloElPerfil();
    }

    [Fact]
    public async Task Guardar_MientrasEscribe_TieneElBloqueoConSuContenidoYLuegoLoSuelta()
    {
        var hash = Sembrar();
        BloqueoLeido? durante = null;

        await _escritor.GuardarAsync(hash, _ =>
        {
            using var flujo = new FileStream(RutaBloqueo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var lector = new StreamReader(flujo, Utf8SinBom);
            durante = BloqueoEjecucion.Leer(lector.ReadToEnd());
            return Nuevo;
        });

        Assert.Equal(new BloqueoLeido(1, "RadarEmpleo", "GuardarPerfil", null, Environment.ProcessId, Ahora, Ahora.AddMinutes(1), false), durante);
        Assert.False(File.Exists(RutaBloqueo));
    }

    /// <summary>
    /// El caso del plan de la F14: el bloqueo de guardar el perfil (mismo pid que la API, sin ejecución), visto desde la
    /// ejecución 12 y con el archivo abierto. No cuenta como caducado (<see cref="BloqueoEjecucion.EstaCaducado"/> no le
    /// aplica la regla de «es de otra ejecución de esta API»), así que ni se intenta borrar: da Ocupado y sigue ahí, en
    /// Windows y en Linux (donde un archivo abierto sí se dejaría borrar).
    /// </summary>
    [Fact]
    public async Task Guardar_MientrasEscribe_UnaEjecucionDeLaMismaApiNoLeQuitaElBloqueo()
    {
        // Con la hora de verdad: así la fecha del archivo no cuenta como futura y lo que decide es el pid y la ejecución.
        _reloj.AhoraUtc = DateTime.UtcNow;
        var hash = Sembrar();
        var deLaEjecucion = BloqueoEjecucion.DeLaApp(TareaAgente.AnalizarEncaje, 12, Environment.ProcessId, _reloj.AhoraUtc, TimeSpan.FromMinutes(5));
        bool? caducadoParaLaEjecucion = null;
        string? ocupadoPor = null;
        var sigueAhi = false;
        var textoDurante = "";

        await _escritor.GuardarAsync(hash, _ =>
        {
            textoDurante = LeerCompartido(RutaBloqueo);
            caducadoParaLaEjecucion = BloqueoEjecucion.EstaCaducado(BloqueoEjecucion.Leer(textoDurante)!, File.GetLastWriteTimeUtc(RutaBloqueo),
                _reloj.AhoraUtc, _ => _reloj.AhoraUtc.AddHours(-1), Environment.ProcessId, ejecucionActual: 12);
            using var intento = _bloqueo.Intentar(deLaEjecucion, _reloj.AhoraUtc);
            ocupadoPor = intento.Cogido ? "(cogido)" : intento.OcupadoPor;
            sigueAhi = File.Exists(RutaBloqueo) && LeerCompartido(RutaBloqueo) == textoDurante;
            return Nuevo;
        });

        Assert.False(caducadoParaLaEjecucion);
        Assert.Equal("otra ventana de RadarEmpleo", ocupadoPor);
        Assert.True(sigueAhi);
        Assert.Contains("\"tarea\":\"GuardarPerfil\"", textoDurante);
        // Y el guardado ha terminado bien, con su bloqueo soltado.
        Assert.Equal(Nuevo, File.ReadAllText(Perfil));
        Assert.False(File.Exists(RutaBloqueo));
    }

    /// <summary>
    /// Una preparación de la F8 de esta misma API con el bloqueo abierto: el guardado espera (409) y no se lo quita. La
    /// preparación lo coge con OTRA instancia de <see cref="BloqueoCompartido"/> (la del test), y el guardado ni siquiera
    /// intenta borrarlo (<c>_caducadosBorrados</c>): lo decide la regla, no que Windows no deje borrar un archivo abierto.
    /// </summary>
    [Fact]
    public async Task Guardar_ConUnaEjecucionDeLaMismaApiTrabajando_Da409SinQuitarleElBloqueo()
    {
        _reloj.AhoraUtc = DateTime.UtcNow;
        var hash = Sembrar();
        using var preparacion = _bloqueo.Intentar(
            BloqueoEjecucion.DeLaApp(TareaAgente.Redactar, 1, Environment.ProcessId, _reloj.AhoraUtc, TimeSpan.FromMinutes(30)), _reloj.AhoraUtc);
        Assert.True(preparacion.Cogido);
        var bloqueo = LeerCompartido(RutaBloqueo);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _escritor.GuardarAsync(hash, _ => Nuevo));

        Assert.Equal((EscritorPerfil.MensajeClaudeTrabajando, CodigosPerfil.Ocupado), (error.Message, error.Codigo));
        Assert.Empty(_caducadosBorrados);
        Assert.Equal(bloqueo, LeerCompartido(RutaBloqueo));
        Assert.Equal(Original, File.ReadAllText(Perfil));
    }

    /// <summary>
    /// Una ejecución ya terminada que no pudo borrar su bloqueo (un antivirus lo tenía abierto al soltarlo): el guardado lo
    /// da por caducado, lo borra y guarda, sin esperar a su fecha.
    /// </summary>
    [Fact]
    public async Task Guardar_ConElBloqueoQueDejoUnaEjecucionYaTerminada_LoBorraYGuarda()
    {
        _reloj.AhoraUtc = DateTime.UtcNow;
        var hash = Sembrar();
        var contenido = BloqueoEjecucion.DeLaApp(TareaAgente.Redactar, 1, Environment.ProcessId, _reloj.AhoraUtc, TimeSpan.FromMinutes(30));
        string dejado;
        using (var ejecucion = _bloqueo.Intentar(contenido, _reloj.AhoraUtc))
        {
            Assert.True(ejecucion.Cogido);
            dejado = LeerCompartido(RutaBloqueo);
        }
        // Lo que habría quedado si el borrado al soltarlo hubiera fallado.
        File.WriteAllText(RutaBloqueo, dejado);

        await _escritor.GuardarAsync(hash, _ => Nuevo);

        Assert.Equal(Nuevo, File.ReadAllText(Perfil));
        Assert.Equal([RutaBloqueo], _caducadosBorrados);
        Assert.False(File.Exists(RutaBloqueo));
    }

    private static string LeerCompartido(string ruta)
    {
        using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var lector = new StreamReader(flujo, Utf8SinBom);
        return lector.ReadToEnd();
    }

    // ---------------------------------------------------------------- lector concurrente

    [Fact]
    public async Task Guardar_ConAlguienLeyendoSinParar_NuncaVeElArchivoAMedias()
    {
        // Dos versiones de tamaño muy distinto: una a medias (truncada o mezclada) no sería ninguna de las dos.
        var corta = string.Concat(Enumerable.Range(0, 200).Select(i => $"línea corta {i}\n"));
        var larga = string.Concat(Enumerable.Range(0, 1200).Select(i => $"línea bastante más larga, la número {i}\r\n"));
        var hash = Sembrar(corta);
        using var parar = new CancellationTokenSource();
        var lecturas = 0;
        var lecturasDurante = 0;
        var ultimo = corta;
        var aMedias = new List<int>();

        var lector = Task.Run(() =>
        {
            while (!parar.IsCancellationRequested)
            {
                byte[] bytes;
                try
                {
                    using var flujo = new FileStream(Perfil, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    bytes = new byte[flujo.Length + 4096];
                    var total = 0;
                    int leidos;
                    while ((leidos = flujo.Read(bytes, total, bytes.Length - total)) > 0) total += leidos;
                    bytes = bytes[..total];
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Justo durante la sustitución Windows puede no dejar abrirlo: eso no es leerlo a medias.
                    continue;
                }
                var texto = Utf8SinBom.GetString(bytes);
                if (texto != corta && texto != larga) aMedias.Add(bytes.Length);
                Interlocked.Increment(ref lecturas);
                // Como un lector de verdad, lo suelta entre lectura y lectura: en Windows, mientras está abierto no se deja sustituir.
                Thread.Sleep(1);
            }
        });

        try
        {
            var cronometro = System.Diagnostics.Stopwatch.StartNew();
            // Hasta 30 guardados y, además, hasta que el lector haya leído al menos 10 veces mientras se guarda (en una
            // máquina cargada puede tardar en arrancar): sin tope de tiempo justo, se sigue guardando lo que haga falta.
            for (var vuelta = 0; vuelta < 30 || (Volatile.Read(ref lecturas) < 10 && cronometro.Elapsed < Esperar.Tope);)
            {
                var texto = vuelta % 2 == 0 ? larga : corta;
                try
                {
                    hash = (await _escritor.GuardarAsync(hash, _ => texto)).Hash;
                    ultimo = texto;
                    vuelta++;
                }
                catch (ReglaNegocioException error) when (error.Message == EscritorPerfil.MensajeNoGuardado && cronometro.Elapsed < Esperar.Tope)
                {
                    // En Windows el lector puede coincidir con todos los intentos de sustituirlo: se rechaza sin cambiar
                    // nada (lo comprueba el propio lector, que sigue viendo una versión entera) y se vuelve a guardar.
                }
                _reloj.Avanzar(TimeSpan.FromSeconds(1));
            }
            lecturasDurante = Volatile.Read(ref lecturas);
        }
        finally
        {
            parar.Cancel();
            await lector;
        }

        Assert.Empty(aMedias);
        Assert.True(lecturasDurante >= 10, $"El lector solo ha leído {lecturasDurante} veces mientras se guardaba.");
        Assert.Equal(ultimo, File.ReadAllText(Perfil));
        AssertSoloElPerfil();
    }

    // ---------------------------------------------------------------- log

    [Fact]
    public async Task Guardar_AlLogSoloVanLosHashesYElNombreDeLaCopia()
    {
        var hash = Sembrar();

        var guardado = await _escritor.GuardarAsync(hash, _ => Nuevo);

        var mensaje = Assert.Single(_registro.Mensajes);
        Assert.Equal($"Perfil guardado: antes {hash}, ahora {guardado.Hash}, copia {guardado.Copia}.", mensaje);
    }

    [Fact]
    public async Task Guardar_CuandoSeRechaza_ElLogNoLlevaTextoDelPerfilNiRutas()
    {
        var hash = Sembrar();
        Directory.CreateDirectory(Path.GetDirectoryName(_carpetaCopias)!);
        File.WriteAllText(_carpetaCopias, "no soy una carpeta");

        await AssertRechazaAsync(EscritorPerfil.MensajeSinCopia, hash);

        var mensaje = Assert.Single(_registro.Mensajes);
        Assert.StartsWith($"No se ha podido copiar el perfil {hash} antes de guardarlo (", mensaje);
        Assert.DoesNotContain("Málaga", mensaje);
        Assert.DoesNotContain("Cádiz", mensaje);
        Assert.DoesNotContain(_raiz, mensaje);
    }

    // ---------------------------------------------------------------- temporales huérfanos

    private string CrearEnCurriculum(string relativa, TimeSpan antiguedad)
    {
        var ruta = Path.Combine(_carpeta, relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, "x");
        File.SetLastWriteTimeUtc(ruta, _reloj.AhoraUtc - antiguedad);
        return ruta;
    }

    [Fact]
    public void LimpiarTemporales_BorraSoloLosDelPerfilViejosDeLaRaiz()
    {
        var viejo = CrearEnCurriculum($"perfil-busqueda.md.{Guid.NewGuid():N}.tmp", TimeSpan.FromHours(2));
        var justo = CrearEnCurriculum($"perfil-busqueda.md.{Guid.NewGuid():N}.tmp", TimeSpan.FromMinutes(11));
        var seQuedan = new[]
        {
            CrearEnCurriculum("perfil-busqueda.md", TimeSpan.FromDays(3)),
            CrearEnCurriculum("ofertas-enviadas.md", TimeSpan.FromDays(3)),
            CrearEnCurriculum($"perfil-busqueda.md.{Guid.NewGuid():N}.tmp", TimeSpan.FromMinutes(5)),
            CrearEnCurriculum($"ofertas-enviadas.md.{Guid.NewGuid():N}.tmp", TimeSpan.FromHours(2)),
            CrearEnCurriculum($"mi-perfil-busqueda.md.{Guid.NewGuid():N}.tmp", TimeSpan.FromHours(2)),
            CrearEnCurriculum($"perfil-busqueda.md.{Guid.NewGuid().ToString("N").ToUpperInvariant()}.tmp", TimeSpan.FromHours(2)),
            CrearEnCurriculum($"perfil-busqueda.md.{Guid.NewGuid():D}.tmp", TimeSpan.FromHours(2)),
            CrearEnCurriculum("perfil-busqueda.md.abc123.tmp", TimeSpan.FromHours(2)),
            CrearEnCurriculum($"perfil-busqueda.md.{Guid.NewGuid():N}.tmp.md", TimeSpan.FromHours(2)),
            CrearEnCurriculum("perfil-busqueda.md.tmp", TimeSpan.FromHours(2)),
            CrearEnCurriculum(Path.Combine("radar", $"perfil-busqueda.md.{Guid.NewGuid():N}.tmp"), TimeSpan.FromHours(2)),
            CrearEnCurriculum(Path.Combine("Archivo", $"perfil-busqueda.md.{Guid.NewGuid():N}.tmp"), TimeSpan.FromHours(2))
        };

        Assert.Equal(2, _escritor.LimpiarTemporalesHuerfanos());

        Assert.False(File.Exists(viejo));
        Assert.False(File.Exists(justo));
        Assert.All(seQuedan, r => Assert.True(File.Exists(r), r));
    }

    [Fact]
    public void LimpiarTemporales_SinNadaQueBorrar_NoCreaNada()
    {
        Assert.Equal(0, _escritor.LimpiarTemporalesHuerfanos());

        Assert.Empty(Directory.GetFileSystemEntries(_carpeta));
        Assert.False(Directory.Exists(_carpetaCopias));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-existe")]
    public void LimpiarTemporales_SinCarpetaCurriculum_DevuelveCero(string? carpeta)
    {
        var rutas = new RutasCurriculum(carpeta == "no-existe" ? Path.Combine(_raiz, carpeta) : carpeta);

        Assert.Equal(0, Crear(rutas, _carpetaCopias).LimpiarTemporalesHuerfanos());
    }

    /// <summary>Log que guarda los mensajes de nivel Information o más.</summary>
    private sealed class RegistroEnMemoria<T> : ILogger<T>
    {
        public List<string> Mensajes { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel < LogLevel.Information) return;
            // Con la excepción, si la hubiera: su mensaje suele llevar la ruta, y eso tampoco va al log.
            lock (Mensajes) Mensajes.Add(exception is null ? formatter(state, exception) : $"{formatter(state, exception)} {exception}");
        }
    }
}
