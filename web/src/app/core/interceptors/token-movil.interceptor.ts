import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { MovilService } from '../../movil/services/movil.service';
import { convertirErrorApi } from '../utils/error-api';

export const CABECERA_TOKEN_MOVIL = 'X-Radar-Token';
export const CODIGO_MOVIL_NO_VINCULADO = 'MovilNoVinculado';

/**
 * Pone el código de acceso del móvil en cada petición a la propia API, y a ninguna otra dirección. Si
 * la API dice que el móvil no está vinculado (o que lo han desvinculado desde el PC), lo olvida y
 * lleva a /vincular. En el PC no hay código: las peticiones salen tal cual
 */
export const tokenMovilInterceptor: HttpInterceptorFn = (peticion, siguiente) => {
  if (!esDeLaApi(peticion.url)) {
    return siguiente(peticion);
  }

  const movil = inject(MovilService);
  const router = inject(Router);
  const token = movil.token();
  const conToken =
    token === null ? peticion : peticion.clone({ setHeaders: { [CABECERA_TOKEN_MOVIL]: token } });

  return siguiente(conToken).pipe(
    catchError((error: unknown) => {
      const convertido = convertirErrorApi(error);
      if (convertido.estado === 401 && convertido.codigo === CODIGO_MOVIL_NO_VINCULADO) {
        // Con un código ya sustituido (por otra pestaña o un vínculo nuevo), el móvil sigue vinculado
        if (movil.olvidar(token) || token === null) {
          void router.navigateByUrl('/vincular');
        }
      }
      return throwError(() => error);
    }),
  );
};

/**
 * Si la URL es de /api o /health de la propia API (environment.apiUrl; vacía = el mismo origen). Una
 * dirección absoluta a otro sitio, aunque su ruta empiece por /api, no lo es
 */
export function esDeLaApi(url: string): boolean {
  const base = environment.apiUrl;
  return url.startsWith(base) && /^\/(api|health)(?:[/?#]|$)/.test(url.slice(base.length));
}
