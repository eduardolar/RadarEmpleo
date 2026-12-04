using RadarEmpleo.Services;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="DatosEnLog"/>: lo que se escribe en el log de un fallo de archivos, sin rutas (llevan el usuario de Windows
/// y el nombre de la persona). Rutas inventadas.
/// </summary>
public class DatosEnLogTests
{
    [Theory]
    [InlineData(@"No se encuentra C:\Users\Ana\AppData\Local\RadarEmpleo\preparaciones\3\cv.docx ahora", "No se encuentra <ruta> ahora")]
    [InlineData(@"El archivo C:\Users\Ana\Desktop\Curriculum\Semana 2026-11-30 (30 nov - 6 dic)\CV_Ana_Ejemplo_NET_Acme.pdf está abierto",
        "El archivo <ruta> está abierto")] // con espacios y paréntesis en la carpeta
    [InlineData(@"Acceso denegado a 'C:\Users\Ana\Desktop\Curriculum\Semana 1'.", "Acceso denegado a '<ruta>'.")] // sin extensión: hasta las comillas
    [InlineData(@"En d:/datos/Ana/cv.docx y en \\servidor\Ana\carta.pdf", "En <ruta> y en <ruta>")]
    [InlineData("Sin carpeta: falta \"C:\\Users\\Ana\"", "Sin carpeta: falta \"<ruta>\"")]
    [InlineData(@"Acceso denegado a 'C:\Users\O'Brien\Desktop\Curriculum\CV_O_Brien_NET_Acme.docx'.", "Acceso denegado a '<ruta>'.")]
    [InlineData(@"Acceso denegado a 'C:\Users\O'Brien\Desktop\Curriculum\Semana 1' al copiar", "Acceso denegado a '<ruta>' al copiar")]
    [InlineData(@"No existe 'C:\Users\O'Brien\Desktop'", "No existe '<ruta>'")] // el apóstrofo del final cierra la ruta
    [InlineData("En //servidor/Ana/Curriculum/carta.pdf y en //servidor/Ana", "En <ruta> y en <ruta>")]
    [InlineData("Bloqueado: CV_Ana_Ejemplo_NET_Acme.docx", "Bloqueado: <ruta>")]
    [InlineData("No se ha podido abrir Carta_Presentacion_Ana_Ejemplo_Acme.pdf ahora", "No se ha podido abrir <ruta> ahora")]
    [InlineData("«CV_Ana_Ejemplo_NET.md» y «Carta_Ana.txt»", "«<ruta>» y «<ruta>»")]
    public void SinRutas_CambiaCadaRutaAbsoluta(string texto, string esperado)
    {
        Assert.Equal(esperado, DatosEnLog.SinRutas(texto));
    }

    [Theory]
    [InlineData("Código 1: Word no ha podido abrir el documento.")]
    [InlineData("Ver https://ejemplo.org/ayuda: no es una ruta del disco.")]
    [InlineData("Ver file:///ayuda y la ruta 'a//b': tampoco.")]
    [InlineData("Tiene que estar junto al CV, como «Carta_Presentacion_…» de la misma empresa.")] // sin extensión
    [InlineData("MI_CV_Ana.docxx y XCV_Ana.docx no son de la app.")]
    [InlineData("Código 0; la última línea no es un objeto JSON: «esto no es JSON <html>».")]
    [InlineData("")]
    [InlineData(null)]
    public void SinRutas_SinRutas_LoDejaIgual(string? texto)
    {
        Assert.Equal(texto, DatosEnLog.SinRutas(texto));
    }

    [Fact]
    public void Fallo_SoloElTipoYElCodigo_SinElMensaje()
    {
        var error = new IOException(@"El proceso no tiene acceso a C:\Users\Ana\Desktop\Curriculum\CV_Ana_NET_Acme.docx", unchecked((int)0x80070020));

        Assert.Equal("IOException, 0x80070020", DatosEnLog.Fallo(error));
    }

    [Theory]
    [InlineData("ana.ejemplo@outlook.example", "a***@outlook.example")]
    [InlineData("rrhh@inditec.example", "r***@inditec.example")]
    [InlineData("", "***")]
    [InlineData(null, "***")]
    [InlineData("@inditec.example", "***")]
    [InlineData("sin-arroba", "***")]
    public void Correo_EnsenaSoloLaPrimeraLetraYElDominio(string? direccion, string esperado)
    {
        Assert.Equal(esperado, DatosEnLog.Correo(direccion));
    }
}
