using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="LimiteCanjear"/>: 5 fallos en una ventana de un minuto que empieza con el primero.</summary>
public class LimiteCanjearTests
{
    private static readonly DateTime Ahora = new(2026, 10, 27, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ConCuatroFallos_SePuede_YConElQuinto_HayQueEsperarLoQueQuedaDeLaVentana()
    {
        var limite = new LimiteCanjear();
        for (var i = 0; i < LimiteCanjear.PorMinuto - 1; i++)
        {
            limite.ApuntarFallo(Ahora.AddSeconds(i * 10));
            Assert.Null(limite.Espera(Ahora.AddSeconds(i * 10)));
        }

        limite.ApuntarFallo(Ahora.AddSeconds(40));

        Assert.Equal(TimeSpan.FromSeconds(20), limite.Espera(Ahora.AddSeconds(40)));
        Assert.Equal(TimeSpan.FromTicks(1), limite.Espera(Ahora.AddMinutes(1).AddTicks(-1)));
        Assert.Null(limite.Espera(Ahora.AddMinutes(1)));
    }

    [Fact]
    public void PasadaLaVentana_LosFallosDejanDeContar_YElSiguienteEmpiezaOtra()
    {
        var limite = new LimiteCanjear();
        for (var i = 0; i < LimiteCanjear.PorMinuto - 1; i++) limite.ApuntarFallo(Ahora);

        // El quinto llega con la ventana ya pasada: empieza una nueva con un solo fallo.
        limite.ApuntarFallo(Ahora.AddMinutes(1));

        Assert.Null(limite.Espera(Ahora.AddMinutes(1)));
        for (var i = 0; i < LimiteCanjear.PorMinuto - 1; i++) limite.ApuntarFallo(Ahora.AddMinutes(1).AddSeconds(30));
        Assert.Equal(TimeSpan.FromSeconds(30), limite.Espera(Ahora.AddMinutes(1).AddSeconds(30)));
    }

    /// <summary>Comprobar dice si el rechazo es el primero de la ventana; en la siguiente ventana, otra vez el primero.</summary>
    [Fact]
    public void Comprobar_SoloElPrimerRechazoDeCadaVentanaEsElPrimero()
    {
        var limite = new LimiteCanjear();
        Assert.Null(limite.Comprobar(Ahora));
        for (var i = 0; i < LimiteCanjear.PorMinuto; i++) limite.ApuntarFallo(Ahora);

        Assert.Equal(new LimiteCanjear.Rechazo(TimeSpan.FromSeconds(50), true), limite.Comprobar(Ahora.AddSeconds(10)));
        Assert.Equal(new LimiteCanjear.Rechazo(TimeSpan.FromSeconds(40), false), limite.Comprobar(Ahora.AddSeconds(20)));
        Assert.Null(limite.Comprobar(Ahora.AddMinutes(1)));

        for (var i = 0; i < LimiteCanjear.PorMinuto; i++) limite.ApuntarFallo(Ahora.AddMinutes(1));
        Assert.Equal(new LimiteCanjear.Rechazo(TimeSpan.FromMinutes(1), true), limite.Comprobar(Ahora.AddMinutes(1)));
    }

    /// <summary>Con el reloj hacia atrás más de una ventana (un cambio de hora del sistema), no se queda bloqueado.</summary>
    [Fact]
    public void ConElRelojHaciaAtrasMasDeUnaVentana_NoSeQuedaBloqueado()
    {
        var limite = new LimiteCanjear();
        for (var i = 0; i < LimiteCanjear.PorMinuto; i++) limite.ApuntarFallo(Ahora);

        Assert.Null(limite.Espera(Ahora.AddHours(-1)));
        Assert.Null(limite.Espera(Ahora.AddMinutes(-1)));
    }

    /// <summary>
    /// Un retroceso menor que la ventana (dos peticiones que leen la hora casi a la vez) no la vacía: cada hora un poco
    /// anterior sigue sumando fallos y bloqueando.
    /// </summary>
    [Fact]
    public void ConElRelojUnPocoHaciaAtras_LosFallosSiguenContando()
    {
        var limite = new LimiteCanjear();
        for (var i = 0; i < LimiteCanjear.PorMinuto; i++) limite.ApuntarFallo(Ahora.AddMilliseconds(-i));

        Assert.Equal(TimeSpan.FromMinutes(1).Add(TimeSpan.FromMilliseconds(5)), limite.Espera(Ahora.AddMilliseconds(-5)));
        Assert.Equal(TimeSpan.FromTicks(1), limite.Espera(Ahora.AddMinutes(1).AddTicks(-1)));
    }
}
