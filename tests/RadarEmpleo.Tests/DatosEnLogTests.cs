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
    public void SinRutas_CambiaCadaRutaAbsoluta(string texto, string esperado)
    {
        Assert.Equal(esperado, DatosEnLog.SinRutas(texto));
    }

    [Theory]
    [InlineData("Código 1: Word no ha podido abrir el documento.")]
    [InlineData("Ver https://ejemplo.org/ayuda: no es una ruta del disco.")]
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
}
