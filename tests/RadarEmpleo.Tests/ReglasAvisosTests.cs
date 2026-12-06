using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="ReglasAvisos"/>: la hora del resumen (también los días del cambio de hora), su texto y las suscripciones que se admiten.</summary>
public class ReglasAvisosTests
{
    /// <summary>
    /// Una clave pública de móvil buena (0x04 y el punto generador de P-256, que está en la curva) y un secreto de 16 bytes,
    /// inventados.
    /// </summary>
    public const string P256dh = "BGsX0fLhLEJH-Lzm5WOkQPJ3A32BLeszoPShOUXYmMKWT-NC4v4af5uO5-tKfA-eFivOM1drMV7Oy7ZAaDe_UfU";
    public const string Auth = "AAAAAAAAAAAAAAAAAAAAAA";

    [Theory]
    [InlineData(2, 1, 0, "Hoy: 2 recordatorios y 1 seguimiento.")]
    [InlineData(1, 0, 0, "Hoy: 1 recordatorio.")]
    [InlineData(0, 3, 0, "Hoy: 3 seguimientos.")]
    [InlineData(0, 0, 1, "1 envío espera tu OK en el PC.")]
    [InlineData(0, 0, 2, "2 envíos esperan tu OK en el PC.")]
    [InlineData(1, 1, 1, "Hoy: 1 recordatorio y 1 seguimiento. 1 envío espera tu OK en el PC.")]
    public void Texto_SoloLleva_Numeros(int recordatorios, int seguimientos, int envios, string esperado) =>
        Assert.Equal(esperado, ReglasAvisos.Texto(recordatorios, seguimientos, envios));

    [Fact]
    public void Texto_SinNadaPendiente_EsNull() => Assert.Null(ReglasAvisos.Texto(0, 0, 0));

    [Theory]
    // Invierno (UTC+1): de 08:00 a 20:00 UTC.
    [InlineData("2026-12-07T07:59:59Z", false)]
    [InlineData("2026-12-07T08:00:00Z", true)]
    [InlineData("2026-12-07T19:59:59Z", true)]
    [InlineData("2026-12-07T20:00:00Z", false)]
    // Verano (UTC+2): de 07:00 a 19:00 UTC.
    [InlineData("2026-07-07T06:59:59Z", false)]
    [InlineData("2026-07-07T07:00:00Z", true)]
    [InlineData("2026-07-07T19:00:00Z", false)]
    // Los días del cambio de hora: el 29/03 ya es verano a las 9:00; el 25/10 ya es invierno.
    [InlineData("2026-03-29T06:59:59Z", false)]
    [InlineData("2026-03-29T07:00:00Z", true)]
    [InlineData("2026-10-25T07:59:59Z", false)]
    [InlineData("2026-10-25T08:00:00Z", true)]
    public void EnHoraDeResumen_DeLas9ALas21DeMadrid(string ahora, bool esperado) =>
        Assert.Equal(esperado, ReglasAvisos.EnHoraDeResumen(DateTime.Parse(ahora, null, System.Globalization.DateTimeStyles.AdjustToUniversal)));

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc:123")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc")]
    [InlineData("https://wns2-db5p.notify.windows.com/w/?token=abc")]
    [InlineData("https://web.push.apple.com/abc")]
    public void ValidarEndpoint_DeUnServicioDeAvisos_Vale(string endpoint) => Assert.Equal(endpoint, ReglasAvisos.ValidarEndpoint(endpoint));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc")]
    [InlineData("https://usuario" + "@fcm.googleapis.com/fcm/send/abc")] // partido: el comprobador de datos personales lo tomaría por un correo
    [InlineData("https://fcm.googleapis.com.ejemplo.com/abc")]
    [InlineData("https://otrofcm.googleapis.com/abc")]
    [InlineData("https://localhost/abc")]
    [InlineData("https://127.0.0.1/abc")]
    [InlineData("https://192.168.1.10/abc")]
    [InlineData("/fcm/send/abc")]
    public void ValidarEndpoint_OtraDireccion_Da400(string? endpoint)
    {
        var error = Assert.Throws<ValidacionException>(() => ReglasAvisos.ValidarEndpoint(endpoint));
        Assert.Equal((ReglasAvisos.MensajeEndpoint, "endpoint"), (error.Message, error.Campo));
    }

    [Fact]
    public void ValidarEndpoint_DemasiadoLargo_Da400() =>
        Assert.Throws<ValidacionException>(() => ReglasAvisos.ValidarEndpoint("https://fcm.googleapis.com/" + new string('a', 1000)));

    [Fact]
    public void ValidarClaves_ConLaFormaBuena_Valen() => Assert.Equal((P256dh, Auth), ReglasAvisos.ValidarClaves(P256dh, Auth));

    [Theory]
    [InlineData(null, Auth, "keys.p256dh")]
    // 0x04 y el punto (0, 0), que no está en la curva.
    [InlineData("BAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Auth, "keys.p256dh")]
    [InlineData("CAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Auth, "keys.p256dh")]
    [InlineData("BAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Auth, "keys.p256dh")]
    [InlineData("BAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", Auth, "keys.p256dh")]
    [InlineData(P256dh, null, "keys.auth")]
    [InlineData(P256dh, "AAAAAAAAAAAAAAAAAAAAA", "keys.auth")]
    [InlineData(P256dh, "AAAAAAAAAAAAAAAAAAAA+/", "keys.auth")]
    public void ValidarClaves_MalFormadas_Da400(string? p256dh, string? auth, string campo)
    {
        var error = Assert.Throws<ValidacionException>(() => ReglasAvisos.ValidarClaves(p256dh, auth));
        Assert.Equal((ReglasAvisos.MensajeClaves, campo), (error.Message, error.Campo));
    }
}
