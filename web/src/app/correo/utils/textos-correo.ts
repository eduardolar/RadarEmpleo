import { EstadoCorreo } from '../interfaces/estado-correo.interface';

export interface DescripcionCorreo {
  etiqueta: string;
  explicacion: string;
}

export const TEXTO_INSTRUCCIONES_CODIGO =
  'Inicia sesión con tu cuenta de Outlook o Hotmail y escribe este código. RadarEmpleo solo podrá enviar correos en tu nombre y leer tu nombre; nunca verá tu contraseña.';

export const TEXTO_MODO_PRUEBA =
  'Modo prueba: por ahora los correos solo pueden ir a tu propia cuenta.';

export const TEXTO_SOLO_DESDE_EL_PC = 'El correo se conecta y se desconecta desde el PC.';

/** Lo que dice el bloque de Ajustes en cada estado, sin términos técnicos */
export function describirCorreo(estado: EstadoCorreo): DescripcionCorreo {
  switch (estado.estado) {
    case 'SinConfigurar':
      return {
        etiqueta: 'Aún no se puede conectar',
        explicacion:
          'Falta registrar RadarEmpleo en Microsoft, un paso que se hace una sola vez. Mientras tanto, las candidaturas se envían a mano.',
      };
    case 'Desconectado':
      return {
        etiqueta: 'Sin conectar',
        explicacion:
          'Conecta tu cuenta de Outlook o Hotmail para enviar las candidaturas desde RadarEmpleo.',
      };
    case 'Conectando':
      return {
        etiqueta: 'Esperando a Microsoft',
        explicacion:
          estado.codigo !== null
            ? TEXTO_INSTRUCCIONES_CODIGO
            : 'Se está conectando la cuenta desde el PC.',
      };
    case 'Conectado':
      return { etiqueta: 'Conectado', explicacion: conectadoComo(estado) };
    case 'Caducado':
      return {
        etiqueta: 'El código ha caducado',
        explicacion: estado.motivo ?? 'Pasó el tiempo sin escribir el código en Microsoft.',
      };
    case 'Error':
      return {
        etiqueta: 'No se ha podido conectar',
        explicacion: estado.motivo ?? 'Microsoft no ha aceptado la conexión.',
      };
  }
}

function conectadoComo(estado: EstadoCorreo): string {
  if (estado.cuenta === null) {
    return 'Los correos salen de tu cuenta de Microsoft.';
  }
  return estado.nombre ? `Como ${estado.nombre} (${estado.cuenta}).` : `Como ${estado.cuenta}.`;
}

/** «14:05» con los minutos y segundos que quedan; nunca negativo */
export function cuentaAtras(ms: number): string {
  const segundos = Math.max(0, Math.ceil(ms / 1000));
  const minutos = Math.floor(segundos / 60);
  return `${minutos}:${String(segundos % 60).padStart(2, '0')}`;
}

/** «microsoft.com/link» para el texto del enlace, sin el https:// ni la barra final */
export function direccionVisible(url: string): string {
  return url.replace(/^https?:\/\//i, '').replace(/\/$/, '');
}
