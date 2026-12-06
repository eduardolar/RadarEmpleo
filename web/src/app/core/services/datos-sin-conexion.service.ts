import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationStart, Router } from '@angular/router';
import { filter } from 'rxjs';
import { hayServiceWorker } from '../utils/hay-service-worker';

/** Hay que volver a borrar lo guardado: al desvincular, una respuesta que estaba en camino puede guardarse después */
export const CLAVE_BORRADO_PENDIENTE = 'radar-empleo.borrado-pendiente';

/** Cuándo se repasa el borrado: más que lo que espera el service worker a la red (10 s en ngsw-config.json) */
export const REPASO_BORRADO_MS = 15_000;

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
  private repaso: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.repaso));
    // Lo que se ve es lo de la pantalla actual: al cambiar de pantalla se empieza de cero
    inject(Router)
      .events.pipe(
        filter((evento) => evento instanceof NavigationStart),
        takeUntilDestroyed(),
      )
      .subscribe(() => this._lecturas.set(new Map()));

    // La app se cerró antes del repaso: se borra otra vez al abrirla
    if (leerMarca()) {
      this.borrar().catch(() => undefined);
    }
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
   * Al desvincular el móvil: fuera las lecturas guardadas y sus horas. Una respuesta que ya estaba en
   * camino puede guardarse después: queda una marca de «borrado pendiente» y se vuelve a borrar al rato
   * (o al abrir la app, si se cierra antes); solo tras ese repaso se quita la marca
   */
  async borrar(): Promise<void> {
    this._lecturas.set(new Map());
    guardarMarca(true);
    clearTimeout(this.repaso);
    this.repaso = setTimeout(() => {
      this.repaso = undefined;
      vaciarCaches()
        .then(() => guardarMarca(false))
        .catch(() => undefined);
    }, REPASO_BORRADO_MS);
    await vaciarCaches();
  }

  /** El móvil se ha vuelto a vincular: lo que guarde a partir de ahora ya no hay que borrarlo */
  cancelarBorrado(): void {
    clearTimeout(this.repaso);
    this.repaso = undefined;
    guardarMarca(false);
  }
}

/**
 * Vacía las cachés de las lecturas. Se vacía cada una en vez de borrarla porque el service worker sigue
 * usando la que ya tiene abierta
 */
async function vaciarCaches(): Promise<void> {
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

function leerMarca(): boolean {
  try {
    return localStorage.getItem(CLAVE_BORRADO_PENDIENTE) !== null;
  } catch {
    return false;
  }
}

function guardarMarca(pendiente: boolean): void {
  try {
    if (pendiente) {
      localStorage.setItem(CLAVE_BORRADO_PENDIENTE, '1');
    } else {
      localStorage.removeItem(CLAVE_BORRADO_PENDIENTE);
    }
  } catch {
    // Sin almacenamiento, el repaso solo vale mientras la app siga abierta
  }
}
