namespace RadarEmpleo.Services.Avisos;

/// <summary>Quién manda los avisos: el servicio de avisos del navegador de verdad o el falso de los tests y las pruebas.</summary>
public enum ProveedorAvisos
{
    WebPush,
    Falso
}

/// <summary>Sección <c>Avisos</c> de appsettings: los avisos por Web Push al móvil (F12).</summary>
public sealed class OpcionesAvisos
{
    public const string Seccion = "Avisos";

    /// <summary>
    /// Carpeta de las claves VAPID (cifradas con DPAPI). Admite variables de entorno. Vacía:
    /// <c>%LOCALAPPDATA%\RadarEmpleo\avisos</c>. Los tests y las pruebas usan siempre una temporal.
    /// </summary>
    public string? CarpetaClaves { get; set; }

    public ProveedorAvisos Proveedor { get; set; } = ProveedorAvisos.WebPush;

    /// <summary>
    /// El contacto de la clave VAPID (<c>sub</c>), <c>mailto:</c> o <c>https:</c>, por si el servicio de avisos tiene que
    /// escribir. Vacío: no se manda (Chrome no lo pide).
    /// </summary>
    public string? Contacto { get; set; }

    /// <summary>La carpeta final de las claves, con las variables de entorno expandidas.</summary>
    public string CarpetaClavesEfectiva() =>
        string.IsNullOrWhiteSpace(CarpetaClaves)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
                "RadarEmpleo", "avisos")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(CarpetaClaves));
}
