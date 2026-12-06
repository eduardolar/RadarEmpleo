import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

// «mailto:», «ftp://»... Lo que va seguido de un número es un puerto, no un esquema («acme.com:8080»)
const OTRO_ESQUEMA = /^[a-z][a-z0-9+.-]*:(?!\d)/i;
const ESQUEMA_WEB = /^https?:\/\//i;

function esUrl(texto: string): URL | null {
  try {
    return new URL(texto);
  } catch {
    return null;
  }
}

/**
 * Deja el enlace listo para guardar: sin esquema, el navegador abriría «www.linkedin.com/jobs/1» como
 * una ruta de la propia app, así que se le pone «https://». Devuelve '' si no hay enlace y null si lo
 * escrito no es una dirección web (otro esquema como mailto:, o un texto que no es un dominio).
 */
export function normalizarEnlace(enlace: string | null | undefined): string | null {
  const limpio = enlace?.trim() ?? '';
  if (limpio === '') {
    return '';
  }
  if (ESQUEMA_WEB.test(limpio)) {
    return esUrl(limpio) ? limpio : null;
  }
  if (OTRO_ESQUEMA.test(limpio)) {
    return null;
  }
  const conEsquema = `https://${limpio.replace(/^\/+/, '')}`;
  return esUrl(conEsquema)?.hostname.includes('.') ? conEsquema : null;
}

/** El enlace normalizado si es https (el único que se abre en otra pestaña desde la app, como en la API); si no, null */
export function enlaceHttps(enlace: string | null | undefined): string | null {
  const normalizado = normalizarEnlace(enlace);
  return normalizado && /^https:\/\//i.test(normalizado) ? normalizado : null;
}

export const enlaceWeb: ValidatorFn = (control: AbstractControl): ValidationErrors | null =>
  normalizarEnlace(control.value as string | null) === null ? { enlaceWeb: true } : null;

/** Como Enlaces.ParaComparar de la API: normalizado, sin la «/» final, en minúsculas y con «https» */
function paraComparar(enlace: string | null | undefined): string | null {
  const normalizado = normalizarEnlace(enlace);
  if (!normalizado) {
    return null;
  }
  const sinBarra = normalizado.replace(/\/+$/, '').toLowerCase();
  return sinBarra.startsWith('http://') ? `https://${sinBarra.slice(7)}` : sinBarra;
}

// Como LinkedIn.IdOferta de la API: solo cifras (6 a 20) y, en «/jobs/view/…», como mucho el título delante
const ID_OFERTA = /^[0-9]{6,20}$/;
const ID_CON_TITULO = /^(?:[^/]*-)?([0-9]{6,20})$/;

/** El primer parámetro con ese nombre (sin mirar mayúsculas), ya decodificado, como hace la API */
function parametro(consulta: string, nombre: string): string | null {
  for (const par of consulta.replace(/^\?+/, '').split('&')) {
    const igual = par.indexOf('=');
    if (igual > 0 && par.slice(0, igual).toLowerCase() === nombre.toLowerCase()) {
      const valor = par.slice(igual + 1);
      try {
        return decodeURIComponent(valor);
      } catch {
        // La API deja tal cual lo que no se puede decodificar
        return valor;
      }
    }
  }
  return null;
}

/**
 * El id de una oferta de LinkedIn, igual que LinkedIn.IdOferta de la API: linkedin.com o un subdominio, sin
 * puerto ni usuario, con «/jobs/view/<id>» o «/comm/jobs/view/<id>» al principio de la ruta (el id puede
 * llevar el título delante) o con «currentJobId=<id>» en una ruta de «/jobs». Null si no lo es
 */
export function idOfertaLinkedIn(enlace: string | null | undefined): string | null {
  const normalizado = normalizarEnlace(enlace);
  const url = normalizado ? esUrl(normalizado) : null;
  if (!url || url.port !== '' || url.username !== '' || url.password !== '') {
    return null;
  }
  const host = url.hostname.toLowerCase();
  if (host !== 'linkedin.com' && !host.endsWith('.linkedin.com')) {
    return null;
  }
  const partes = url.pathname.split('/').filter((p) => p !== '');
  const vista =
    partes[0] === 'jobs' && partes[1] === 'view'
      ? partes[2]
      : partes[0] === 'comm' && partes[1] === 'jobs' && partes[2] === 'view'
        ? partes[3]
        : undefined;
  const conTitulo = vista === undefined ? null : ID_CON_TITULO.exec(vista);
  if (conTitulo) {
    return conTitulo[1];
  }
  const actual = partes[0] === 'jobs' ? parametro(url.search, 'currentJobId') : null;
  return actual !== null && ID_OFERTA.test(actual) ? actual : null;
}

/**
 * Si dos enlaces llevan a la misma oferta, como Enlaces.MismaOferta de la API: dos de LinkedIn, por su id; si
 * no, por cómo se comparan los enlaces. Sirve para avisar de que al guardar con otro se quita el texto pegado
 */
export function mismaOferta(a: string | null | undefined, b: string | null | undefined): boolean {
  const idA = idOfertaLinkedIn(a);
  const idB = idOfertaLinkedIn(b);
  return idA !== null && idB !== null ? idA === idB : paraComparar(a) === paraComparar(b);
}
