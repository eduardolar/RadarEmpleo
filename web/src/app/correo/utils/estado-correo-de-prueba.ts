import { EstadoCorreo } from '../interfaces/estado-correo.interface';

// Solo para los tests: la respuesta de /api/correo/estado, por defecto desconectado y desde el PC

export function crearEstadoCorreo(cambios: Partial<EstadoCorreo> = {}): EstadoCorreo {
  return {
    configurado: true,
    estado: 'Desconectado',
    codigo: null,
    url: null,
    expiraEn: null,
    cuenta: null,
    nombre: null,
    motivo: null,
    soloACuentaConectada: true,
    puedeConectar: true,
    puedeCancelar: false,
    puedeDesconectar: false,
    ...cambios,
  };
}

/** Esperando el código: vale 15 min desde `ahora` */
export function crearConectando(ahora: Date, cambios: Partial<EstadoCorreo> = {}): EstadoCorreo {
  return crearEstadoCorreo({
    estado: 'Conectando',
    codigo: 'ABCD-1234',
    url: 'https://microsoft.com/link',
    expiraEn: new Date(ahora.getTime() + 15 * 60_000).toISOString(),
    puedeConectar: false,
    puedeCancelar: true,
    ...cambios,
  });
}

export function crearConectado(cambios: Partial<EstadoCorreo> = {}): EstadoCorreo {
  return crearEstadoCorreo({
    estado: 'Conectado',
    cuenta: 'persona.ejemplo@hotmail.com',
    nombre: 'Persona Ejemplo',
    puedeConectar: false,
    puedeDesconectar: true,
    ...cambios,
  });
}
