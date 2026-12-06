import { Injectable, signal } from '@angular/core';
import { hayServiceWorker } from '../utils/hay-service-worker';

export const CLAVE_ULTIMA_RESPUESTA = 'radar-empleo.ultima-respuesta';

/** Lo que el service worker guarda cada lectura («maxAge» de ngsw-config.json) */
const VIGENCIA_MS = 7 * 24 * 60 * 60 * 1000;

/** Las cachés de las lecturas del service worker de Angular («ngsw:/:1:data:lecturas:cache» y sus tablas) */
const CACHE_DE_DATOS = /^ngsw:.*:data:/;

/**
 * Lo que queda en el dispositivo para verse sin el PC (F12): las lecturas que guarda el service worker
 * (grupo «lecturas» de ngsw-config.json) y la hora de la última vez que respondió la API
 */
@Injectable({ providedIn: 'root' })
export class DatosSinConexionService {
  private readonly _ultimaRespuesta = signal<Date | null>(leerFecha());
  readonly ultimaRespuesta = this._ultimaRespuesta.asReadonly();

  /** La API ha respondido: lo que se vea a partir de ahora es de este momento */
  apuntarRespuesta(ahora = new Date()): void {
    this._ultimaRespuesta.set(ahora);
    try {
      localStorage.setItem(CLAVE_ULTIMA_RESPUESTA, ahora.toISOString());
    } catch {
      // Sin almacenamiento solo se pierde la hora del aviso
    }
  }

  /**
   * La hora de lo que se ve sin el PC, o null si no hay copia: sin service worker (ng serve, la demo)
   * no se guarda nada, y pasados 7 días el service worker ya no la da
   */
  copiaDe(ahora: Date): Date | null {
    const ultima = this._ultimaRespuesta();
    if (ultima === null || !this.conServiceWorker()) {
      return null;
    }
    return ahora.getTime() - ultima.getTime() <= VIGENCIA_MS ? ultima : null;
  }

  conServiceWorker(): boolean {
    return hayServiceWorker();
  }

  /**
   * Al desvincular el móvil: fuera la hora y las lecturas guardadas. Se vacía cada caché en vez de
   * borrarla porque el service worker sigue usando la que ya tiene abierta
   */
  async borrar(): Promise<void> {
    this._ultimaRespuesta.set(null);
    try {
      localStorage.removeItem(CLAVE_ULTIMA_RESPUESTA);
    } catch {
      // Sin almacenamiento no había nada guardado
    }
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

function leerFecha(): Date | null {
  try {
    const valor = localStorage.getItem(CLAVE_ULTIMA_RESPUESTA);
    const fecha = valor === null ? null : new Date(valor);
    return fecha !== null && !Number.isNaN(fecha.getTime()) ? fecha : null;
  } catch {
    return null;
  }
}
