import { HttpInterceptorFn, HttpRequest, HttpResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { DatosSinConexionService } from '../services/datos-sin-conexion.service';

/** Las lecturas que guarda el service worker (grupo «lecturas» de ngsw-config.json), sin la consulta */
const LECTURA = /^\/api\/(?:panel\/hoy|candidaturas(?:\/[^/]+)?|estadisticas)$/;

/**
 * Apunta de qué hora es cada lectura que guarda el service worker: la de su cabecera Date, que es la de
 * cuando la API la dio. Si el PC no responde y el service worker da la guardada, la cabecera es la de
 * entonces, y el aviso de «El PC no responde» dice de cuándo es lo que se ve
 */
export const horaLecturasInterceptor: HttpInterceptorFn = (peticion, siguiente) => {
  const ruta = rutaDeLectura(peticion);
  if (ruta === null) {
    return siguiente(peticion);
  }
  const datos = inject(DatosSinConexionService);
  return siguiente(peticion).pipe(
    tap((evento) => {
      if (evento instanceof HttpResponse) {
        datos.apuntarLectura(ruta, horaDe(evento.headers.get('Date')));
      }
    }),
  );
};

/** La ruta de una lectura de las que guarda el service worker (p. ej. «/api/candidaturas/7»), o null */
export function rutaDeLectura(
  peticion: HttpRequest<unknown>,
  base = environment.apiUrl,
): string | null {
  if (peticion.method !== 'GET' || !peticion.url.startsWith(base)) {
    return null;
  }
  const ruta = peticion.url.slice(base.length).split(/[?#]/)[0];
  return LECTURA.test(ruta) ? ruta : null;
}

/** Sin cabecera Date (o ilegible), la respuesta acaba de llegar de la API */
function horaDe(cabecera: string | null): Date {
  const ms = cabecera === null ? Number.NaN : Date.parse(cabecera);
  return Number.isNaN(ms) ? new Date() : new Date(ms);
}
