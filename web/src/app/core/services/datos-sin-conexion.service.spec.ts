import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { DatosSinConexionService } from './datos-sin-conexion.service';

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
  });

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
});
