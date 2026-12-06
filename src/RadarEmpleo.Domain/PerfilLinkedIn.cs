namespace RadarEmpleo.Domain;

/// <summary>
/// Los largos de los apartados del perfil de LinkedIn (F16a, apartado 3.4 del plan): los de LinkedIn conocidos a hoy, que
/// valen para lo que Eduardo pega y para lo que propone Claude. Viven solo aquí; el esquema de MejorarLinkedIn los repite y
/// un test comprueba que cuadran.
/// </summary>
public static class LimitesLinkedIn
{
    public const int LargoTitular = 220, LargoAcercaDe = 2_600;
    public const int MaximoAptitudes = 100, LargoAptitud = 80;
    public const int MaximoPuestos = 10, LargoCargo = 100, LargoEmpresa = 100, LargoTextoPuesto = 2_000;

    /// <summary>Todo lo pegado junto.</summary>
    public const int LargoTotalPegado = 30_000;

    /// <summary>Lo que Claude puede proponer de una vez, y lo de cada propuesta.</summary>
    public const int MaximoPropuestas = 20, LargoPorque = 400, MaximoApoyos = 3, LargoApoyo = 200;
}

/// <summary>El apartado del perfil de LinkedIn al que se refiere una propuesta (el <c>apartado</c> del esquema).</summary>
public enum ApartadoLinkedIn
{
    Titular,
    AcercaDe,
    Aptitud,
    Experiencia
}

/// <summary>Qué hace una propuesta con su apartado (el <c>accion</c> del esquema).</summary>
public enum AccionLinkedIn
{
    Cambiar,
    Anadir,
    Quitar
}
