import { HttpErrorResponse } from '@angular/common/http';
import { catchError, MonoTypeOperatorFunction, throwError } from 'rxjs';
import { leerToken } from '../../movil/utils/token-guardado';
import { ErrorApi } from '../interfaces/error-api.interface';
import { errorSinConexion } from './texto-sin-conexion';

const VOLVER_A_PROBAR = 'Vuelve a probar en un momento.';

const POR_CODIGO: Record<number, string> = {
  404: 'No se ha encontrado.',
  409: 'No se puede hacer esa operación ahora.',
};
// 502-504 sin cuerpo: los da el proxy de ng serve (o Tailscale en el móvil) cuando la API está parada
const SIN_API = new Set([502, 503, 504]);

/** En un móvil vinculado la API es el PC (como en el indicador de Inicio) */
function sinConexion(): string {
  return errorSinConexion(leerToken() !== null);
}

/**
 * Convierte la respuesta de error de la API (ProblemDetails en español) en un mensaje legible y los
 * errores por campo de los 400. Si no hay ProblemDetails (sin conexión, un 500 sin cuerpo...), da
 * un mensaje genérico.
 */
export function convertirErrorApi(error: unknown): ErrorApi {
  if (!(error instanceof HttpErrorResponse)) {
    return {
      estado: 0,
      mensaje: `Ha ocurrido un error inesperado. ${VOLVER_A_PROBAR}`,
      errores: {},
    };
  }

  if (error.status === 0) {
    return { estado: 0, mensaje: sinConexion(), errores: {} };
  }

  const problema = esObjeto(error.error) ? error.error : {};
  const errores = leerErrores(problema['errors']);
  const inesperado = `Ha ocurrido un error inesperado (código ${error.status}). ${VOLVER_A_PROBAR}`;
  // El título de un 500 solo dice que ha fallado: se sustituye por el mensaje que dice qué hacer
  const titulo = error.status >= 500 ? null : textoNoVacio(problema['title']);
  const mensaje =
    textoNoVacio(problema['detail']) ??
    titulo ??
    POR_CODIGO[error.status] ??
    (SIN_API.has(error.status) ? sinConexion() : inesperado);

  const convertido: ErrorApi = { estado: error.status, mensaje, errores };
  const detalle = textoNoVacio(problema['detail']);
  if (detalle !== null) {
    convertido.detalle = detalle;
  }
  const codigo = textoNoVacio(problema['codigo']);
  if (codigo !== null) {
    convertido.codigo = codigo;
  }
  const activa = idEntero(problema['preparacionActivaId']);
  if (activa !== null) {
    convertido.preparacionActivaId = activa;
  }
  const envioActivo = idEntero(problema['envioActivoId']);
  if (envioActivo !== null) {
    convertido.envioActivoId = envioActivo;
  }
  const ejecucion = idEntero(problema['ejecucionId']);
  if (ejecucion !== null) {
    convertido.ejecucionId = ejecucion;
  }
  const enConflicto = problema['propuestasEnConflicto'];
  if (Array.isArray(enConflicto) && enConflicto.every((id) => idEntero(id) !== null)) {
    convertido.propuestasEnConflicto = enConflicto;
  }
  return convertido;
}

/** Los errores de las operaciones llegan a quien se suscribe ya convertidos en ErrorApi */
export function conErrorApi<T>(): MonoTypeOperatorFunction<T> {
  return catchError((error: unknown) => throwError(() => convertirErrorApi(error)));
}

function leerErrores(valor: unknown): Record<string, string[]> {
  if (!esObjeto(valor)) {
    return {};
  }

  const errores: Record<string, string[]> = {};
  for (const [campo, mensajes] of Object.entries(valor)) {
    const lista = Array.isArray(mensajes) ? mensajes.filter((m) => typeof m === 'string') : [];
    if (lista.length > 0) {
      errores[campo] = lista;
    }
  }
  return errores;
}

function esObjeto(valor: unknown): valor is Record<string, unknown> {
  return typeof valor === 'object' && valor !== null && !Array.isArray(valor);
}

function textoNoVacio(valor: unknown): string | null {
  return typeof valor === 'string' && valor.trim() !== '' ? valor : null;
}

function idEntero(valor: unknown): number | null {
  return typeof valor === 'number' && Number.isInteger(valor) ? valor : null;
}
