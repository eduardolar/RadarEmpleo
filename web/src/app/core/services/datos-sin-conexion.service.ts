import { inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationStart, Router } from '@angular/router';
import { filter } from 'rxjs';
import { hayServiceWorker } from '../utils/hay-service-worker';

/** Las cachés de las lecturas del service worker de Angular («ngsw:/:1:data:lecturas:cache» y sus tablas) */
const CACHE_DE_DATOS = /^ngsw:.*:data:/;

/**
 * Lo que queda en el dispositivo para verse sin el PC (F12): las lecturas que guarda el service worker
 * (grupo «lecturas» de ngsw-config.json). Y de cuándo es lo que hay en pantalla: la hora a la que la API
 * dio cada lectura (su cabecera Date, que el service worker guarda con la respuesta)
 */
@Injectable({ providedIn: 'root' })
export class DatosSinConexionService {
  /** La hora de cada lectura de la pantalla actual, por ruta (sin la consulta: otra lista sustituye a la anterior) */
  private readonly _lecturas = signal<ReadonlyMap<string, Date>>(new Map());

  constructor() {
    // Lo que se ve es lo de la pantalla actual: al cambiar de pantalla se empieza de cero
    inject(Router)
      .events.pipe(
        filter((evento) => evento instanceof NavigationStart),
        takeUntilDestroyed(),
      )
      .subscribe(() => this._lecturas.set(new Map()));
  }

  /** La API (o el service worker, con lo que guardó) ha dado esta lectura, de la hora `fecha` */
  apuntarLectura(ruta: string, fecha: Date): void {
    this._lecturas.update((lecturas) => new Map(lecturas).set(ruta, fecha));
  }

  /**
   * La hora de lo más antiguo que hay en pantalla, o null si no hay nada guardado que enseñar: sin
   * service worker (ng serve, la demo) no se guarda nada, y en una pantalla sin lecturas no hay hora
   */
  copiaDe(): Date | null {
    const fechas = [...this._lecturas().values()].map((fecha) => fecha.getTime());
    if (fechas.length === 0 || !this.conServiceWorker()) {
      return null;
    }
    return new Date(Math.min(...fechas));
  }

  conServiceWorker(): boolean {
    return hayServiceWorker();
  }

  /**
   * Al desvincular el móvil: fuera las lecturas guardadas y sus horas. Se vacía cada caché en vez de
   * borrarla porque el service worker sigue usando la que ya tiene abierta
   */
  async borrar(): Promise<void> {
    this._lecturas.set(new Map());
    // Solo existe en contextos seguros (https o localhost)
    const almacen = globalThis.caches as CacheStorage | undefined;
    if (!almacen) {
      return;
    }
    const nombres = (await almacen.keys()).filter((nombre) => CACHE_DE_DATOS.test(nombre));
    await Promise.all(
      nombres.map(async (nombre) => {
        const cache = await almacen.open(nombre);
        const peticiones = await cache.keys();
        await Promise.all(peticiones.map((peticion) => cache.delete(peticion)));
      }),
    );
  }
}
