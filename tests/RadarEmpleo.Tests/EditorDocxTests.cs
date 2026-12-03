using RadarEmpleo.Domain;
using RadarEmpleo.Services.Documentos;
using static RadarEmpleo.Tests.DocxDePrueba;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="EditorDocx"/> con .docx creados en el propio test: cambia el texto conservando el formato, no toca lo
/// demás, rechaza lo que no se puede cambiar sin escribir nada y nunca abre el original para escribir.
/// </summary>
public sealed class EditorDocxTests : IDisposable
{
    private const string Negrita = "<w:b/><w:color w:val=\"1F3864\"/>";

    private static readonly string Cv =
        "<w:p><w:pPr><w:pStyle w:val=\"Titulo\"/></w:pPr>" + R("Persona Ejemplo") + "</w:p>" +
        P(R("Desarrollador "), R("backend ", Negrita), "<w:proofErr w:type=\"spellStart\"/>",
            R("senior", Negrita + "<w:lang w:val=\"en-US\"/>"), R(" con ganas")) +
        Tabla(
            Celda(P(R("2019 – 2023")), fondo: "D9E2F3") + Celda(P(R("Empresa Inventada", "<w:i/>")) + P(R("Mantuve la API de pedidos"))),
            Celda(P(R("Idiomas"))) + Celda(P(R("Inglés "), R("C1", Negrita)))) +
        P(R("Oculto", "<w:vanish/>"), R("persona.ejemplo@example.com"));

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-docx-{Guid.NewGuid():N}");

    public EditorDocxTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => Directory.Delete(_carpeta, recursive: true);

    private static void AssertRechazado(string cuerpo, string mensaje, params CambioTramo[] cambios)
    {
        using var docx = Crear(cuerpo);
        var antes = docx.ToArray();

        var ex = Assert.Throws<ValidacionException>(() => EditorDocx.Aplicar(docx, cambios));

        Assert.Equal(mensaje, ex.Message);
        Assert.Equal("cambios", ex.Campo);
        Assert.Equal(antes, docx.ToArray());
    }

    [Fact]
    public void Cambia_el_texto_en_el_primer_run_con_su_formato_y_vacia_los_demas_runs_del_tramo()
    {
        using var docx = Crear(Cv);
        var antes = Cuerpo(docx);

        EditorDocx.Aplicar(docx, [new CambioTramo("p2.t2", "de servicios web")]);

        // Solo cambia el contenido de los dos runs del tramo: lo demás del cuerpo queda letra por letra igual.
        var vacio = "<w:r><w:rPr><w:b /><w:color w:val=\"1F3864\" /><w:lang w:val=\"en-US\" /></w:rPr></w:r>";
        var despues = Cuerpo(docx);
        Assert.Contains("<w:r><w:rPr><w:b /><w:color w:val=\"1F3864\" /></w:rPr><w:t xml:space=\"preserve\">de servicios web</w:t></w:r>", despues);
        Assert.Contains(vacio, despues);
        Assert.Equal(
            antes.Replace("backend ", "de servicios web").Replace(vacio.Replace("</w:r>", "<w:t xml:space=\"preserve\">senior</w:t></w:r>"), vacio),
            despues);
    }

    [Fact]
    public void Tras_editar_los_ids_son_los_mismos_y_solo_cambia_el_texto_pedido_tambien_en_las_tablas()
    {
        using var docx = Crear(Cv);
        var antes = LectorDocx.Tramos(docx);

        EditorDocx.Aplicar(docx,
        [
            new CambioTramo("p5.t1", "Diseñé y mantuve la API de pedidos"),
            new CambioTramo("p2.t1", "Programador"),
            new CambioTramo("p2.t3", "")
        ]);

        var despues = LectorDocx.Tramos(docx);
        Assert.Equal(
        [
            new Tramo("p1.t1", "Persona Ejemplo", false),
            Tramo.Partir("p2.t1", "Programador ", false),
            new Tramo("p2.t2", "backend senior", false),
            new Tramo("p3.t1", "2019 – 2023", true),
            new Tramo("p4.t1", "Empresa Inventada", false),
            new Tramo("p5.t1", "Diseñé y mantuve la API de pedidos", false),
            new Tramo("p6.t1", "Idiomas", false),
            Tramo.Partir("p7.t1", "Inglés ", false),
            new Tramo("p7.t2", "C1", true),
            new Tramo("p8.t2", "persona.ejemplo@example.com", true)
        ], despues.Tramos);
        Assert.Equal(antes.Tramos.Count - 1, despues.Tramos.Count);
        Assert.Equal(antes.TramosOcultos, despues.TramosOcultos);
    }

    [Fact]
    public void Los_saltos_de_linea_y_los_tabuladores_del_texto_nuevo_se_escriben_como_los_de_Word()
    {
        using var docx = Crear(P(R("Una línea", "<w:i/>")));
        Assert.Empty(FallosDeEsquema(docx));

        EditorDocx.Aplicar(docx, [new CambioTramo("p1.t1", "Madrid\tRemoto\r\nHíbrido ")]);

        Assert.Contains(
            "<w:r><w:rPr><w:i /></w:rPr><w:t xml:space=\"preserve\">Madrid</w:t><w:tab /><w:t xml:space=\"preserve\">Remoto</w:t>" +
            "<w:br /><w:t xml:space=\"preserve\">Híbrido </w:t></w:r>", Cuerpo(docx));
        Assert.Equal([Tramo.Partir("p1.t1", "Madrid\tRemoto\nHíbrido ", false)], LectorDocx.Tramos(docx).Tramos);
        Assert.Empty(FallosDeEsquema(docx));
    }

    [Fact]
    public void Solo_se_reescribe_el_cuerpo_y_el_resultado_sigue_siendo_un_docx_valido()
    {
        const string estilos = "<w:style   w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>";
        using var docx = Crear(Cv.Replace("<w:pStyle w:val=\"Titulo\"/>", "<w:pStyle w:val=\"Normal\"/>"), estilos, principal =>
        {
            PonerTema(principal);
            Escribir(principal.AddNewPart<DocumentFormat.OpenXml.Packaging.HeaderPart>(), "hdr", P(R("Persona   Ejemplo")));
        });
        var antes = Archivos(docx);
        var fallosAntes = FallosDeEsquema(docx);

        EditorDocx.Aplicar(docx, [new CambioTramo("p2.t2", "de servicios\tweb\ny más"), new CambioTramo("p5.t1", "")]);

        // Los estilos, el tema y el encabezado quedan byte a byte como estaban (con sus espacios de más y todo).
        var despues = Archivos(docx);
        Assert.Equal(antes.Keys.Order(), despues.Keys.Order());
        Assert.Equal(["word/document.xml"], antes.Keys.Where(nombre => !antes[nombre].SequenceEqual(despues[nombre])));
        // El validador de OpenXml no encuentra nada que no estuviera ya (a la tabla de prueba le falta su rejilla).
        Assert.Equal(fallosAntes, FallosDeEsquema(docx));
    }

    [Fact]
    public void Editar_al_lado_de_un_simbolo_o_de_un_campo_los_deja_como_estaban()
    {
        const string simbolo = "<w:r><w:sym w:font=\"Wingdings\" w:char=\"F0FC\"/></w:r>";
        const string campo =
            "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>1</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        using var docx = Crear(P(R("Antes"), simbolo, R("Después"), campo));
        var antes = Cuerpo(docx);

        EditorDocx.Aplicar(docx, [new CambioTramo("p1.t1", "Primero"), new CambioTramo("p1.t2", "Segundo")]);

        Assert.Equal(antes.Replace("Antes", "Primero").Replace("Después", "Segundo"), Cuerpo(docx));
        Assert.Equal(
        [
            new Tramo("p1.t1", "Primero", false),
            new Tramo("p1.t2", "Segundo", false),
            new Tramo("p1.t3", "1", true)
        ], LectorDocx.Tramos(docx).Tramos);
        var ex = Assert.Throws<ValidacionException>(() => EditorDocx.Aplicar(docx, [new CambioTramo("p1.t3", "7")]));
        Assert.Equal("El tramo «p1.t3» es fijo (un año, un nivel de idioma, un dato de contacto o un campo) y no se puede cambiar.", ex.Message);
    }

    [Fact]
    public void Con_un_tramo_de_formato_dudoso_el_documento_no_se_edita()
    {
        using var docx = Crear("<w:p><w:r><w:t>Normal</w:t></w:r><w:r><w:rPr><w:emboss/></w:rPr><w:t>Con relieve</w:t></w:r></w:p>");
        var antes = docx.ToArray();

        var ex = Assert.Throws<ReglaNegocioException>(() => EditorDocx.Aplicar(docx, [new CambioTramo("p1.t1", "Nuevo")]));

        Assert.Equal(
            "No vale como CV de partida: tiene texto con un formato que la app no sabe leer, como un efecto de texto o un " +
            "color raro (quítaselo en Word y vuelve a intentarlo).", ex.Message);
        Assert.Equal(antes, docx.ToArray());
    }

    /// <summary>El texto de cada párrafo tal como queda en el archivo, se vea o no.</summary>
    private static List<string> Parrafos(Stream docx)
    {
        docx.Position = 0;
        using var documento = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(docx, false);
        return [.. documento.MainDocumentPart!.Document!.Body!.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().Select(p => p.InnerText)];
    }

    [Fact]
    public void El_texto_nuevo_va_entre_los_espacios_de_los_bordes_del_tramo()
    {
        using var docx = Crear(P(R("Desarrollador "), R("Java", Negrita), R(" con ganas")));

        EditorDocx.Aplicar(docx, [new CambioTramo("p1.t1", "Programador"), new CambioTramo("p1.t3", "y experiencia")]);

        Assert.Equal(["Programador Java y experiencia"], Parrafos(docx));
        Assert.Equal(
        [
            new Tramo("p1.t1", "Programador", false, Despues: " "),
            new Tramo("p1.t2", "Java", false),
            new Tramo("p1.t3", "y experiencia", false, Antes: " ")
        ], LectorDocx.Tramos(docx).Tramos);
    }

    public static TheoryData<string, string, string[]> Vaciados => new()
    {
        { "espacios a los dos lados", P(R("Soy"), R(" muy ", Negrita), R("bueno")), ["p1.t2"] },
        { "el espacio ya está en lo de antes", P(R("Soy "), R("muy ", Negrita), R("bueno")), ["p1.t2"] },
        { "el espacio ya está en lo de después", P(R("Soy"), R(" muy", Negrita), R(" bueno")), ["p1.t2"] },
        { "dos tramos seguidos vaciados", P(R("Soy"), R(" muy ", Negrita), R(" pero que muy ", "<w:i/>"), R("bueno")), ["p1.t2", "p1.t3"] },
        // Lo oculto no separa: si contara como vecino, se perdería el espacio y quedaría «Soybueno» a la vista.
        { "un texto oculto entre el tramo y la palabra de al lado", P(R("Soy"), R(" muy ", Negrita), R(" x", "<w:vanish/>"), R("bueno")), ["p1.t2"] }
    };

    [Theory]
    [MemberData(nameof(Vaciados))]
    public void Al_vaciar_un_tramo_se_van_sus_bordes_sin_pegar_las_palabras_de_al_lado(string caso, string parrafo, string[] vaciados)
    {
        using var docx = Crear(parrafo + P(R("Al final"), R(" fin", Negrita)));

        EditorDocx.Aplicar(docx, [.. vaciados.Select(id => new CambioTramo(id, "")), new CambioTramo("p2.t2", "")]);

        Assert.True(Parrafos(docx).Select(p => p.Replace(" x", "", StringComparison.Ordinal)).SequenceEqual(["Soy bueno", "Al final"]), caso);
    }

    [Fact]
    public void Sin_cambios_la_copia_queda_byte_a_byte_igual()
    {
        using var docx = Crear(Cv);
        var antes = docx.ToArray();

        EditorDocx.Aplicar(docx, []);

        Assert.Equal(antes, docx.ToArray());
    }

    [Fact]
    public void Ida_y_vuelta_escribir_en_cada_tramo_su_mismo_texto_deja_la_misma_lectura()
    {
        using var docx = Crear(Cv);
        var antes = LectorDocx.Tramos(docx);

        EditorDocx.Aplicar(docx, [.. antes.Tramos.Where(t => !t.Fijo).Select(t => new CambioTramo(t.Id, t.Nucleo))]);

        var despues = LectorDocx.Tramos(docx);
        Assert.Equal(antes.Tramos, despues.Tramos);
        Assert.Equal(antes.TramosOcultos, despues.TramosOcultos);
        Assert.Equal(antes.MotivoNoApto, despues.MotivoNoApto);
        // El estilo del título, la tabla y el fondo de la celda siguen ahí.
        var cuerpo = Cuerpo(docx);
        Assert.Contains("<w:pStyle w:val=\"Titulo\" />", cuerpo);
        Assert.Contains("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"D9E2F3\" />", cuerpo);
        Assert.Equal(2, cuerpo.Split("<w:tr>").Length - 1);
    }

    [Theory]
    [InlineData("p99.t1")]
    [InlineData("p2.t9")]
    [InlineData("p8.t1")] // está en el documento, pero oculto: para quien pide el cambio no existe
    [InlineData("")]
    [InlineData("P2.T1")]
    public void Rechaza_un_tramo_que_no_existe_y_no_escribe_nada(string id) =>
        AssertRechazado(Cv, $"El tramo «{id}» no existe en el documento.",
            new CambioTramo("p2.t1", "Esto no se llega a escribir"), new CambioTramo(id, "Nuevo"));

    [Fact]
    public void El_id_que_no_existe_se_cita_recortado_y_sin_caracteres_raros() =>
        AssertRechazado(Cv, "El tramo «p1.t1scriptaaaaaaaaa» no existe en el documento.",
            new CambioTramo("p1.t1<script>" + new string('a', 50), "Nuevo"));

    [Theory]
    [InlineData("p3.t1")] // años
    [InlineData("p7.t2")] // nivel de idioma
    [InlineData("p8.t2")] // correo
    public void Rechaza_un_tramo_fijo_y_no_escribe_nada(string id) =>
        AssertRechazado(Cv,
            $"El tramo «{id}» es fijo (un año, un nivel de idioma, un dato de contacto o un campo) y no se puede cambiar.",
            new CambioTramo("p2.t1", "Esto no se llega a escribir"), new CambioTramo(id, "Inglés C2"));

    [Fact]
    public void Rechaza_un_tramo_repetido() =>
        AssertRechazado(Cv, "El tramo «p2.t1» está repetido en los cambios.",
            new CambioTramo("p2.t1", "Uno"), new CambioTramo("p2.t1", "Dos"));

    [Theory]
    [InlineData("Con un control \u0001 dentro")]
    [InlineData("Con un retorno suelto \r dentro")]
    public void Rechaza_un_texto_que_no_se_puede_escribir_en_el_xml(string texto) =>
        AssertRechazado(Cv, "El texto nuevo del tramo «p2.t1» lleva caracteres que no se pueden escribir en un documento.",
            new CambioTramo("p2.t1", texto));

    [Fact]
    public void Rechaza_medio_par_de_utf16_y_acepta_el_par_entero()
    {
        // Fuera de un InlineData: xUnit cambia el medio par por U+FFFD al pasar el dato.
        AssertRechazado(Cv, "El texto nuevo del tramo «p2.t1» lleva caracteres que no se pueden escribir en un documento.",
            new CambioTramo("p2.t1", "Con medio par " + (char)0xD83D + " suelto"));

        using var docx = Crear(Cv);
        EditorDocx.Aplicar(docx, [new CambioTramo("p2.t1", "Con el par entero \U0001F600")]);
        Assert.Equal("Con el par entero \U0001F600 ", LectorDocx.Tramos(docx).Tramos.Single(t => t.Id == "p2.t1").Texto);
    }

    [Fact]
    public void Rechaza_un_cambio_sin_texto() =>
        AssertRechazado(Cv, "Falta el texto nuevo del tramo «p2.t1».", new CambioTramo("p2.t1", null!));

    [Fact]
    public void No_edita_un_documento_que_no_vale_como_cv_de_partida()
    {
        using var docx = Crear(P(R("Visible"), "<w:del w:id=\"1\" w:author=\"x\"><w:r><w:delText>borrado</w:delText></w:r></w:del>"));
        var antes = docx.ToArray();

        var ex = Assert.Throws<ReglaNegocioException>(() => EditorDocx.Aplicar(docx, [new CambioTramo("p1.t1", "Nuevo")]));

        Assert.Equal("No vale como CV de partida: tiene cambios sin aceptar (control de cambios).", ex.Message);
        Assert.Equal(antes, docx.ToArray());
    }

    // --- Siempre sobre una copia ---

    private string Guardar(string nombre, string cuerpo)
    {
        var ruta = Path.Combine(_carpeta, nombre);
        using var docx = Crear(cuerpo);
        File.WriteAllBytes(ruta, docx.ToArray());
        return ruta;
    }

    [Fact]
    public void CopiarYAplicar_escribe_en_la_copia_y_deja_el_original_como_estaba()
    {
        var original = Guardar("CV_original.docx", Cv);
        var bytesOriginal = File.ReadAllBytes(original);
        var copia = Path.Combine(_carpeta, "CV_copia.docx");

        // Con el original abierto por otro programa (Word lo deja así) también se puede copiar.
        using (new FileStream(original, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            EditorDocx.CopiarYAplicar(original, copia, [new CambioTramo("p5.t1", "Diseñé la API de pedidos")]);

        Assert.Equal(bytesOriginal, File.ReadAllBytes(original));
        using var leida = File.OpenRead(copia);
        Assert.Equal("Diseñé la API de pedidos", LectorDocx.Tramos(leida).Tramos.Single(t => t.Id == "p5.t1").Texto);
    }

    [Fact]
    public void CopiarYAplicar_nunca_pisa_un_archivo_que_ya_existe_ni_el_propio_original()
    {
        var original = Guardar("CV_original.docx", Cv);
        var otro = Guardar("CV_otro.docx", P(R("Otro documento")));
        var bytesOriginal = File.ReadAllBytes(original);
        var bytesOtro = File.ReadAllBytes(otro);

        Assert.Throws<IOException>(() => EditorDocx.CopiarYAplicar(original, otro, [new CambioTramo("p2.t1", "Nuevo")]));
        Assert.Throws<IOException>(() => EditorDocx.CopiarYAplicar(original, original, [new CambioTramo("p2.t1", "Nuevo")]));

        Assert.Equal(bytesOtro, File.ReadAllBytes(otro));
        Assert.Equal(bytesOriginal, File.ReadAllBytes(original));
    }

    [Fact]
    public void CopiarYAplicar_no_deja_la_copia_si_los_cambios_no_valen()
    {
        var original = Guardar("CV_original.docx", Cv);
        var copia = Path.Combine(_carpeta, "CV_copia.docx");

        var ex = Assert.Throws<ValidacionException>(() => EditorDocx.CopiarYAplicar(original, copia, [new CambioTramo("p3.t1", "2010 – 2023")]));

        Assert.Equal("El tramo «p3.t1» es fijo (un año, un nivel de idioma, un dato de contacto o un campo) y no se puede cambiar.", ex.Message);
        Assert.False(File.Exists(copia));
        Assert.Equal(["CV_original.docx"], Directory.GetFiles(_carpeta).Select(Path.GetFileName));
    }
}
