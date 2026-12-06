using System.Buffers.Text;
using System.Security.Cryptography;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Avisos;

/// <summary>
/// El par de claves VAPID (P-256) con el que el PC firma los avisos. Se genera la primera vez que hace falta y se guarda en
/// <see cref="Archivo"/>, cifrado con DPAPI para el usuario de Windows (como el token del correo). Si el archivo existe pero
/// no se puede leer, no se pisa: las suscripciones de los móviles van atadas a esa clave.
/// </summary>
public sealed class ClavesVapid(string carpeta)
{
    public const string Archivo = "vapid.dat";

    private const int LargoPublica = 65, LargoPrivada = 32;

    /// <summary>Lo que se mezcla con DPAPI: otra app del mismo usuario no lo descifra sin saberlo.</summary>
    private static readonly byte[] Entropia = "RadarEmpleo.Avisos.Vapid"u8.ToArray();

    private readonly Lock _cerrojo = new();
    private (string Publica, string Privada)? _claves;

    public string Ruta => Path.Combine(carpeta, Archivo);

    /// <summary>Las claves en base64url (la pública sin comprimir, 65 bytes; la privada, 32). 409 fuera de Windows o si no se pueden leer.</summary>
    public (string Publica, string Privada) Obtener()
    {
        lock (_cerrojo) return _claves ??= Cargar();
    }

    private (string, string) Cargar()
    {
        if (!OperatingSystem.IsWindows())
            throw new ReglaNegocioException(MensajesAvisos.NoDisponibles, MensajesAvisos.CodigoNoDisponibles);

        byte[] datos;
        if (File.Exists(Ruta))
        {
            try
            {
                datos = ProtectedData.Unprotect(File.ReadAllBytes(Ruta), Entropia, DataProtectionScope.CurrentUser);
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
            {
                datos = [];
            }
            if (datos.Length != LargoPublica + LargoPrivada)
                throw new ReglaNegocioException(
                    $"{MensajesAvisos.NoDisponibles} No se pueden leer sus claves: borra «{Archivo}» de la carpeta de los avisos y vuelve a activarlos en el móvil.",
                    MensajesAvisos.CodigoNoDisponibles);
        }
        else
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var parametros = ecdsa.ExportParameters(includePrivateParameters: true);
            datos = [4, .. parametros.Q.X!, .. parametros.Q.Y!, .. parametros.D!];
            Directory.CreateDirectory(carpeta);
            // A un temporal y luego a su sitio: un corte a medias no deja un archivo roto, y si dos lo crean a la vez gana el primero.
            var temporal = Ruta + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(temporal, ProtectedData.Protect(datos, Entropia, DataProtectionScope.CurrentUser));
            try
            {
                File.Move(temporal, Ruta);
            }
            catch (IOException) when (File.Exists(Ruta))
            {
                File.Delete(temporal);
                return Cargar();
            }
        }
        return (Base64Url.EncodeToString(datos.AsSpan(0, LargoPublica)), Base64Url.EncodeToString(datos.AsSpan(LargoPublica)));
    }
}
