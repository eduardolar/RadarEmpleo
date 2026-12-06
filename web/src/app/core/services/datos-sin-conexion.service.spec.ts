import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import {
  CLAVE_BORRADO_PENDIENTE,
  DatosSinConexionService,
  REPASO_BORRADO_MS,
} from './datos-sin-conexion.service';

/** Un Cache Storage en memoria, con lo justo que usa el servicio */
function crearCaches(contenido: Record<string, string[]>): CacheStorage {
  const cachés = new Map(
    Object.entries(contenido).map(([nombre, urls]) => [nombre, new Set(urls)]),
  );
  return {
    keys: async () => [...cachés.keys()],
    open: async (nombre: string) => {
      const urls = cachés.get(nombre)!;
      return {
        keys: async () => [...urls].map((url) => new Request(url)),
        delete: async (peticion: Request) => urls.delete(peticion.url),
        añadir: (url: string) => urls.add(url),
      } as unknown as Cache;
    },
    urls: (nombre: string) => [...cachés.get(nombre)!],
  } as unknown as CacheStorage;
}

describe('DatosSinConexionService', () => {
  const ahora = new Date('2026-12-04T10:00:00Z');

  beforeEach(() => localStorage.clear());
  afterEach(() => {
    localStorage.clear();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  /** Lo que queda en una caché del Cache Storage en memoria */
  function urlsDe(caches: CacheStorage, nombre: string): string[] {
    return (caches as unknown as { urls: (nombre: string) => string[] }).urls(nombre);
  }

  /** Una respuesta que estaba en camino y se guarda después de borrar */
  async function guardarTarde(caches: CacheStorage, nombre: string, url: string): Promise<void> {
    const cache = (await caches.open(nombre)) as unknown as { añadir: (url: string) => void };
    cache.añadir(url);
  }

  function crear(conServiceWorker = true): DatosSinConexionService {
    TestBed.configureTestingModule({ providers: [provideRouter([{ path: '**', children: [] }])] });
    const service = TestBed.inject(DatosSinConexionService);
    vi.spyOn(service, 'conServiceWorker').mockReturnValue(conServiceWorker);
    return service;
  }

  it('lo que se ve es de la hora de la lectura más antigua de la pantalla', () => {
    const service = crear();
    const antes = new Date(ahora.getTime() - 3 * 3600_000);

    service.apuntarLectura('/api/candidaturas/7', ahora);
    service.apuntarLectura('/api/candidaturas', antes);

    expect(service.copiaDe()).toEqual(antes);
  });

  it('otra respuesta de la misma lectura sustituye a la anterior', () => {
    const service = crear();
    service.apuntarLectura('/api/panel/hoy', new Date(ahora.getTime() - 3600_000));

    service.apuntarLectura('/api/panel/hoy', ahora);

    expect(service.copiaDe()).toEqual(ahora);
  });

  it('sin lecturas en pantalla, o sin service worker, no hay hora', () => {
    expect(crear().copiaDe()).toBeNull();

    TestBed.resetTestingModule();
    const sinServiceWorker = crear(false);
    sinServiceWorker.apuntarLectura('/api/panel/hoy', ahora);
    expect(sinServiceWorker.copiaDe()).toBeNull();
  });

  it('al cambiar de pantalla se olvidan las horas de la anterior', async () => {
    const service = crear();
    service.apuntarLectura('/api/candidaturas/7', ahora);

    await TestBed.inject(Router).navigateByUrl('/inicio');

    expect(service.copiaDe()).toBeNull();
  });

  it('al borrar vacía las lecturas del service worker y deja el resto (la app, otras webs)', async () => {
    const caches = crearCaches({
      'ngsw:/:1:data:lecturas:cache': ['https://pc.example/api/candidaturas/7'],
      'ngsw:/:db:1:data:lecturas:lru': ['https://pc.example/lru'],
      'ngsw:/:db:1:data:lecturas:age': ['https://pc.example/api/candidaturas/7'],
      'ngsw:/:abc123:assets:app:cache': ['https://pc.example/main.js'],
      'otra-cache': ['https://pc.example/otra'],
    });
    vi.stubGlobal('caches', caches);
    const service = crear();
    service.apuntarLectura('/api/candidaturas/7', ahora);

    await service.borrar();

    const urls = (caches as unknown as { urls: (nombre: string) => string[] }).urls;
    expect(urls('ngsw:/:1:data:lecturas:cache')).toEqual([]);
    expect(urls('ngsw:/:db:1:data:lecturas:lru')).toEqual([]);
    expect(urls('ngsw:/:db:1:data:lecturas:age')).toEqual([]);
    expect(urls('ngsw:/:abc123:assets:app:cache')).toEqual(['https://pc.example/main.js']);
    expect(urls('otra-cache')).toEqual(['https://pc.example/otra']);
    expect(service.copiaDe()).toBeNull();
  });

  it('sin Cache Storage (http sin cifrar, navegador viejo) borrar no falla', async () => {
    vi.stubGlobal('caches', undefined);
    const service = crear();

    await expect(service.borrar()).resolves.toBeUndefined();
  });

  describe('borrado pendiente', () => {
    const LECTURAS = 'ngsw:/:1:data:lecturas:cache';
    const FICHA = 'https://pc.example/api/candidaturas/7';

    it('al rato vuelve a borrar lo que llegó tarde y solo entonces quita la marca', async () => {
      vi.useFakeTimers();
      const caches = crearCaches({ [LECTURAS]: [FICHA] });
      vi.stubGlobal('caches', caches);
      const service = crear();

      await service.borrar();
      expect(urlsDe(caches, LECTURAS)).toEqual([]);
      expect(localStorage.getItem(CLAVE_BORRADO_PENDIENTE)).toBe('1');

      await guardarTarde(caches, LECTURAS, FICHA);
      await vi.advanceTimersByTimeAsync(REPASO_BORRADO_MS - 1);
      expect(urlsDe(caches, LECTURAS)).toEqual([FICHA]);
      expect(localStorage.getItem(CLAVE_BORRADO_PENDIENTE)).toBe('1');

      await vi.advanceTimersByTimeAsync(1);
      expect(urlsDe(caches, LECTURAS)).toEqual([]);
      expect(localStorage.getItem(CLAVE_BORRADO_PENDIENTE)).toBeNull();
    });

    it('si la app se cerró antes del repaso, borra al abrirla y otra vez al rato', async () => {
      vi.useFakeTimers();
      localStorage.setItem(CLAVE_BORRADO_PENDIENTE, '1');
      const caches = crearCaches({ [LECTURAS]: [FICHA] });
      vi.stubGlobal('caches', caches);

      crear();
      await vi.advanceTimersByTimeAsync(0);
      expect(urlsDe(caches, LECTURAS)).toEqual([]);
      expect(localStorage.getItem(CLAVE_BORRADO_PENDIENTE)).toBe('1');

      await guardarTarde(caches, LECTURAS, FICHA);
      await vi.advanceTimersByTimeAsync(REPASO_BORRADO_MS);
      expect(urlsDe(caches, LECTURAS)).toEqual([]);
      expect(localStorage.getItem(CLAVE_BORRADO_PENDIENTE)).toBeNull();
    });

    it('sin marca, al abrir no borra nada', async () => {
      const caches = crearCaches({ [LECTURAS]: [FICHA] });
      vi.stubGlobal('caches', caches);

      crear();
      await Promise.resolve();

      expect(urlsDe(caches, LECTURAS)).toEqual([FICHA]);
    });

    it('al volver a vincular se cancela el repaso y se quita la marca', async () => {
      vi.useFakeTimers();
      const caches = crearCaches({ [LECTURAS]: [] });
      vi.stubGlobal('caches', caches);
      const service = crear();
      await service.borrar();

      service.cancelarBorrado();
      await guardarTarde(caches, LECTURAS, FICHA);
      await vi.advanceTimersByTimeAsync(REPASO_BORRADO_MS);

      expect(urlsDe(caches, LECTURAS)).toEqual([FICHA]);
      expect(localStorage.getItem(CLAVE_BORRADO_PENDIENTE)).toBeNull();
    });
  });
});
