using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Services.Contratos;

/// <summary>
/// La conexión del correo para Ajustes (<c>GET /api/correo/estado</c> y la respuesta de los POST de <c>/api/correo</c>).
/// Nunca lleva el token. Desde el móvil (o la demo, o una web ajena) se ve el estado, pero sin el código ni su enlace y
/// con todos los <c>puede*</c> a false.
/// </summary>
/// <param name="Configurado">Si hay <c>Correo:ClientId</c> (en la demo, nunca).</param>
/// <param name="Estado">SinConfigurar, Desconectado, Conectando, Conectado, Caducado o Error.</param>
/// <param name="Codigo">Solo en Conectando y desde el PC: lo que Eduardo escribe en <paramref name="Url"/>.</param>
/// <param name="Url">Solo en Conectando y desde el PC: la página de Microsoft donde se escribe el código.</param>
/// <param name="ExpiraEn">Solo en Conectando y desde el PC: cuándo caduca el código (UTC).</param>
/// <param name="Cuenta">La dirección de la cuenta conectada (también en Caducado).</param>
/// <param name="Nombre">El nombre visible de la cuenta, si Microsoft lo ha dado.</param>
/// <param name="Motivo">En Caducado o Error, qué ha pasado (para enseñarlo tal cual).</param>
/// <param name="SoloACuentaConectada">Modo prueba: solo se puede enviar a la propia cuenta conectada.</param>
/// <param name="PuedeConectar">Desde aquí se puede pulsar «Conectar» (Desconectado, Caducado o Error).</param>
/// <param name="PuedeCancelar">Desde aquí se puede cancelar la conexión en marcha (Conectando).</param>
/// <param name="PuedeDesconectar">Desde aquí se puede quitar la cuenta (Conectado, Caducado o Error).</param>
public sealed record EstadoCorreoDto(
    bool Configurado,
    EstadoConexionCorreo Estado,
    string? Codigo,
    string? Url,
    DateTime? ExpiraEn,
    string? Cuenta,
    string? Nombre,
    string? Motivo,
    bool SoloACuentaConectada,
    bool PuedeConectar,
    bool PuedeCancelar,
    bool PuedeDesconectar)
{
    /// <summary>La foto de <paramref name="estado"/> para quien pregunta: con <paramref name="desdeElPc"/> false, sin código ni acciones.</summary>
    public static EstadoCorreoDto Desde(EstadoCorreo estado, OpcionesCorreo opciones, bool desdeElPc)
    {
        var e = estado.Estado;
        var conCodigo = desdeElPc && e == EstadoConexionCorreo.Conectando;
        return new EstadoCorreoDto(
            opciones.Configurado,
            e,
            conCodigo ? estado.Codigo : null,
            conCodigo ? estado.Url : null,
            conCodigo ? estado.ExpiraEnUtc?.UtcDateTime : null,
            estado.Cuenta,
            estado.Nombre,
            estado.Motivo,
            opciones.SoloACuentaConectada,
            PuedeConectar: desdeElPc && e is EstadoConexionCorreo.Desconectado or EstadoConexionCorreo.Caducado or EstadoConexionCorreo.Error,
            PuedeCancelar: desdeElPc && e == EstadoConexionCorreo.Conectando,
            PuedeDesconectar: desdeElPc && e is EstadoConexionCorreo.Conectado or EstadoConexionCorreo.Caducado or EstadoConexionCorreo.Error);
    }
}
