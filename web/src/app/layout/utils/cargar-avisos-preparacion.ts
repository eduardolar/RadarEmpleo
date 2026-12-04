import { InjectionToken, Type } from '@angular/core';

/**
 * Descarga el aviso de las preparaciones que acaban en cualquier pantalla. Con import(): arrastra los
 * servicios de candidaturas y preparaciones, que no hacen falta para pintar la primera pantalla
 * (170 kB). Es un token para poder probar en los tests que la descarga falle
 */
export const CARGAR_AVISOS_PREPARACION = new InjectionToken<() => Promise<Type<unknown>>>(
  'CARGAR_AVISOS_PREPARACION',
  {
    providedIn: 'root',
    factory: () => () =>
      import('../../preparaciones/services/avisos-preparacion.service').then(
        (m) => m.AvisosPreparacionService,
      ),
  },
);
