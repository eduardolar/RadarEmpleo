import { EstadoCorreo } from '../interfaces/estado-correo.interface';

export interface DescripcionCorreo {
  etiqueta: string;
  /** Sin ella, lo que hay que hacer va aparte (los pasos con el código) */
  explicacion: string | null;
}

/** Lo que se enseña en vez de la dirección que manda la API si no es de Microsoft */
export const DIRECCION_MICROSOFT = 'microsoft.com/link';

export const PASOS_CONECTAR: readonly string[] = [
  `Copia el código y abre ${DIRECCION_MICROSOFT}.`,
  'Inicia sesión con tu cuenta de Outlook o Hotmail (si te pide elegir cuenta, elige desde la que quieres enviar las candidaturas), pega el código y pulsa «Aceptar» en los permisos.',
  'Vuelve aquí: se conectará solo.',
];

export const TEXTO_PRIVACIDAD =
  'RadarEmpleo solo podrá enviar correos en tu nombre y ver tu nombre y tu dirección; nunca verá tu contraseña.';

export const TEXTO_MODO_PRUEBA =
  'De momento, en pruebas: los correos solo se envían a tu propia dirección, no a las empresas.';

export const TEXTO_SOLO_DESDE_EL_PC =
  'Para conectar o desconectar el correo, abre RadarEmpleo en el PC.';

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
          'Conecta tu cuenta de Outlook o Hotmail para enviar las candidaturas desde RadarEmpleo. Recibirás un código para escribirlo en la web de Microsoft; RadarEmpleo nunca verá tu contraseña.',
      };
    case 'Conectando':
      // Sin código es que se pregunta desde el móvil: el código solo se enseña en el PC
      return estado.codigo !== null
        ? { etiqueta: 'Falta escribir el código en Microsoft', explicacion: null }
        : {
            etiqueta: 'Conectando el correo',
            explicacion: 'El código para conectar el correo se ve en el PC: abre RadarEmpleo allí.',
          };
    case 'Conectado':
      return { etiqueta: 'Conectado', explicacion: conectadoComo(estado) };
    // La cuenta estaba conectada, pero Microsoft pide volver a iniciar sesión
    case 'Caducado':
      return {
        etiqueta: 'Hay que volver a conectar',
        explicacion:
          estado.motivo ??
          `Microsoft pide iniciar sesión otra vez con ${estado.cuenta ?? 'tu cuenta'}.`,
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
    return 'Las candidaturas saldrán de tu cuenta de Microsoft.';
  }
  return estado.nombre
    ? `Las candidaturas saldrán de ${estado.cuenta}, firmadas como ${estado.nombre}.`
    : `Las candidaturas saldrán de ${estado.cuenta}.`;
}

/** «14 min 37 s», «15 min» o, por debajo del minuto, «45 s»; nunca negativo */
export function cuentaAtras(ms: number): string {
  const total = Math.max(0, Math.ceil(ms / 1000));
  const minutos = Math.floor(total / 60);
  const segundos = total % 60;
  if (minutos === 0) {
    return `${segundos} s`;
  }
  return segundos === 0 ? `${minutos} min` : `${minutos} min ${segundos} s`;
}

const HOSTS_MICROSOFT = new Set([
  'microsoft.com',
  'www.microsoft.com',
  'login.microsoftonline.com',
  'login.live.com',
]);

/** La dirección donde se escribe el código, solo si es https y de Microsoft; si no, null */
export function urlMicrosoft(url: string | null): string | null {
  if (url === null) {
    return null;
  }
  try {
    const leida = new URL(url);
    const valida =
      leida.protocol === 'https:' &&
      HOSTS_MICROSOFT.has(leida.hostname) &&
      leida.port === '' &&
      leida.username === '' &&
      leida.password === '';
    return valida ? leida.href : null;
  } catch {
    return null;
  }
}

/** «microsoft.com/link» para los textos, sin el https:// ni la barra final */
export function direccionVisible(url: string): string {
  return url.replace(/^https?:\/\//i, '').replace(/\/$/, '');
}
