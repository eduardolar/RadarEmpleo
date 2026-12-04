namespace RadarEmpleo.Services.Correo;

/// <summary>Quién manda los correos: Microsoft Graph de verdad o el falso de los tests y las pruebas.</summary>
public enum ProveedorCorreo
{
    Graph,
    Falso
}

/// <summary>
/// Sección <c>Correo</c> de appsettings: la conexión con la cuenta de Outlook.com de Eduardo (F9). Sin
/// <see cref="ClientId"/> el correo no está disponible.
/// </summary>
public sealed class OpcionesCorreo
{
    public const string Seccion = "Correo";

    /// <summary>Solo cuentas personales de Microsoft (Outlook.com, Hotmail).</summary>
    public const string AutoridadPorDefecto = "https://login.microsoftonline.com/consumers";

    /// <summary>Los permisos delegados que se piden; MSAL añade <c>offline_access</c> por su cuenta.</summary>
    public static readonly IReadOnlyList<string> Permisos = ["Mail.Send", "User.Read"];

    /// <summary>
    /// El «Id. de aplicación (cliente)» del registro de la app en Microsoft Entra. Va en <c>appsettings.Local.json</c>
    /// (fuera de git). Vacío: correo sin configurar.
    /// </summary>
    public string? ClientId { get; set; }

    public string Autoridad { get; set; } = AutoridadPorDefecto;

    /// <summary>
    /// Carpeta de la caché del token (cifrada con DPAPI) y de <c>cuenta.json</c>. Admite variables de entorno. Vacía:
    /// <c>%LOCALAPPDATA%\RadarEmpleo\correo</c>. Los tests y las pruebas usan siempre una temporal.
    /// </summary>
    public string? CarpetaToken { get; set; }

    public ProveedorCorreo Proveedor { get; set; } = ProveedorCorreo.Graph;

    /// <summary>Con true, solo se puede enviar a la propia cuenta conectada (hasta pasar la prueba real).</summary>
    public bool SoloACuentaConectada { get; set; } = true;

    /// <summary>Tope de los adjuntos de un correo, sumados (Graph admite 4 MB por petición contando el base64).</summary>
    public int MaximoAdjuntosBytes { get; set; } = 2_621_440;

    /// <summary>Lo que se espera a Graph al enviar un correo.</summary>
    public TimeSpan TiempoEnvio { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>¿Hay <see cref="ClientId"/>?</summary>
    public bool Configurado => !string.IsNullOrWhiteSpace(ClientId);

    /// <summary>La carpeta final del token, con las variables de entorno expandidas.</summary>
    public string CarpetaTokenEfectiva() =>
        string.IsNullOrWhiteSpace(CarpetaToken)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
                "RadarEmpleo", "correo")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(CarpetaToken));
}
