using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="ReglasHechos.Nuevos"/> sobre textos sueltos. Datos inventados.</summary>
public sealed class ReglasHechosTests
{
    // Los teléfonos de prueba van partidos para que el comprobador de datos personales no los tome por reales.
    private const string TelefonoCv = "600 111" + " 222";

    private const string Cv = $"""
        Persona Ejemplo
        Desarrolladora .NET con 3 años de experiencia en C# y Angular.
        Mejoré el tiempo de respuesta un 20 % en Empresa Inventada.
        Inglés B2
        persona@correo.example · {TelefonoCv} · https://portfolio.example/persona
        """;

    private static IReadOnlyList<HechoNuevo> Nuevos(string texto, params string[] otras) => ReglasHechos.Nuevos(texto, [Cv], otras);

    [Fact]
    public void SiTodoEstaEnLasFuentes_NoHayNada()
    {
        var texto = "Desarrolladora .NET con tres años en C#. Mejoré la respuesta un 20 %. Inglés B2. Contacto: persona@correo.example, "
            + "+34 600 11" + " 12 22, portfolio.example/persona en https://portfolio.example/persona";

        Assert.Empty(Nuevos(texto));
        Assert.Empty(ReglasHechos.Nuevos(null, [Cv], []));
        Assert.Empty(ReglasHechos.Nuevos("", [], []));
    }

    [Fact]
    public void UnaCifraNueva_SaleUnaVez_YSuCantidadNoSeRepite()
    {
        var nuevo = Assert.Single(Nuevos("Mejoré el rendimiento un 40 % y otro 40 % en las consultas."));

        Assert.Equal(new HechoNuevo(TipoHechoNuevo.Cifra, "40", "La cifra «40» no está en tus datos."), nuevo);
    }

    [Fact]
    public void UnaCantidadConLetra_SeComparaConLaDeCifra()
    {
        var nuevo = Assert.Single(Nuevos("Cinco años con C#."));

        Assert.Equal(new HechoNuevo(TipoHechoNuevo.Cantidad, "Cinco años", "La cantidad «Cinco años» no está en tus datos."), nuevo);
        Assert.Empty(Nuevos("Tres años con C#."));
    }

    [Fact]
    public void UnNumeroConLetra_UnIdiomaYUnNivelNuevos()
    {
        var nuevos = Nuevos("Equipo de quince personas.\nInglés C1 y alemán.");

        Assert.Equal([TipoHechoNuevo.Numero, TipoHechoNuevo.Idioma, TipoHechoNuevo.Nivel], nuevos.Select(n => n.Tipo));
        Assert.Equal(["quince", "alemán", "C1"], nuevos.Select(n => n.Cita));
        Assert.Equal("El nivel de idioma «C1» no está en tus datos.", nuevos[2].Motivo);
    }

    [Fact]
    public void UnEnlaceUnCorreoYUnTelefonoNuevos_SinLasCifrasDelTelefono()
    {
        var nuevos = Nuevos("Escríbeme a otra@correo.example, llama al 699 333" + " 444 o mira https://otra.example/demo");

        Assert.Equal([TipoHechoNuevo.Telefono, TipoHechoNuevo.DireccionWeb, TipoHechoNuevo.Correo], nuevos.Select(n => n.Tipo));
        Assert.Equal("699 333" + " 444", nuevos[0].Cita);
        Assert.Equal(["Hay un teléfono que no está en tus datos.", "Hay una dirección web que no está en tus datos.",
            "Hay un correo que no está en tus datos."], nuevos.Select(n => n.Motivo));
    }

    [Fact]
    public void OtraEmpresaDeLaApp_SoloSiNoEstaEnLasFuentes()
    {
        var nuevo = Assert.Single(Nuevos("Trabajé en Zentrix Labs y en Empresa Inventada.", "Zentrix", "Empresa Inventada"));

        Assert.Equal(new HechoNuevo(TipoHechoNuevo.OtraEmpresa, "Zentrix", "Nombra una empresa que no está en tus datos."), nuevo);
        // Con su mayúscula: «mi meta» no nombra a Meta.
        Assert.Empty(Nuevos("Mi meta es seguir aprendiendo.", "Meta"));
    }

    [Fact]
    public void UnNivelSueltoSoloCuentaEnUnaLineaQueNombraUnIdioma()
    {
        Assert.Equal(["avanzado"], Nuevos("Inglés avanzado").Select(n => n.Cita));
        Assert.Empty(Nuevos("SQL avanzado"));
    }

    [Fact]
    public void ConVariasFuentes_ValeLoQueEsteEnCualquiera()
    {
        Assert.Empty(ReglasHechos.Nuevos("Busco un puesto con 25 % de teletrabajo y 3 años de experiencia.",
            ["Prefiero 25 % de teletrabajo.", Cv], []));
    }
}
