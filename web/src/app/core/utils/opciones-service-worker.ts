import { inject, isDevMode } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import { SwRegistrationOptions } from '@angular/service-worker';
import { filter, take } from 'rxjs';
import { SistemaService } from '../services/sistema.service';

/**
 * Cuándo se registra el service worker (F12). Solo con el build de producción: con ng serve no hay.
 * Y solo en modo Local (el PC por su build y el móvil), cuando la API ya ha respondido. En la demo no se
 * registra: sus datos se vuelven a sembrar cada hora y los comparten todos los visitantes, así que una
 * copia de hace días enseñaría candidaturas que ya no existen. Se puede instalar igual, con el manifest.
 * `desarrollo` solo lo cambian los tests, que corren en modo desarrollo
 */
export function opcionesServiceWorker(desarrollo = isDevMode()): SwRegistrationOptions {
  const enLocal = toObservable(inject(SistemaService).info).pipe(
    filter((info) => info?.modo === 'Local'),
    take(1),
  );
  return { enabled: !desarrollo, registrationStrategy: () => enLocal };
}
