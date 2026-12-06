import { DOCUMENT, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { SwUpdate, VersionEvent } from '@angular/service-worker';
import { filter, fromEvent } from 'rxjs';
import { hayServiceWorker } from '../utils/hay-service-worker';

/** «nueva»: el service worker ya tiene la versión nueva. «rota»: la guardada no se puede seguir usando */
export type AvisoActualizacion = 'nueva' | 'rota';

/** Avisa cuando hay una versión nueva de la web (tras recompilarla en el PC) y recarga para tomarla */
@Injectable({ providedIn: 'root' })
export class ActualizacionService {
  private readonly documento = inject(DOCUMENT);

  private readonly _aviso = signal<AvisoActualizacion | null>(null);
  readonly aviso = this._aviso.asReadonly();

  constructor() {
    // Sin provideServiceWorker (los tests) no hay nada que vigilar
    const swUpdate = inject(SwUpdate, { optional: true });
    if (!swUpdate?.isEnabled) {
      return;
    }
    swUpdate.versionUpdates
      .pipe(
        filter((evento: VersionEvent) => evento.type === 'VERSION_READY'),
        takeUntilDestroyed(),
      )
      .subscribe(() => this._aviso.set('nueva'));
    swUpdate.unrecoverable.pipe(takeUntilDestroyed()).subscribe(() => this._aviso.set('rota'));

    // La app instalada vuelve del segundo plano sin recargar: al verla otra vez se pregunta
    fromEvent(this.documento, 'visibilitychange')
      .pipe(
        filter(() => this.documento.visibilityState === 'visible' && hayServiceWorker()),
        takeUntilDestroyed(),
      )
      .subscribe(() => swUpdate.checkForUpdate().catch(() => false));
  }

  recargar(): void {
    this.documento.location.reload();
  }
}
