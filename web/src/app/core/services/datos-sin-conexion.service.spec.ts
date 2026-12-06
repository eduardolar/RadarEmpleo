import { TestBed } from '@angular/core/testing';
import { CLAVE_ULTIMA_RESPUESTA, DatosSinConexionService } from './datos-sin-conexion.service';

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
  });

  it('apunta la hora de la última respuesta y la recuerda al volver a abrir', () => {
    TestBed.inject(DatosSinConexionService).apuntarRespuesta(ahora);

    expect(localStorage.getItem(CLAVE_ULTIMA_RESPUESTA)).toBe(ahora.toISOString());
    TestBed.resetTestingModule();
    expect(TestBed.inject(DatosSinConexionService).ultimaRespuesta()).toEqual(ahora);
  });

  it('solo hay copia con service worker y durante 7 días, lo que la guarda el service worker', () => {
    const service = TestBed.inject(DatosSinConexionService);
    service.apuntarRespuesta(ahora);
    const conServiceWorker = vi.spyOn(service, 'conServiceWorker').mockReturnValue(false);

    expect(service.copiaDe(ahora)).toBeNull();

    conServiceWorker.mockReturnValue(true);
    const seisDias = new Date(ahora.getTime() + 6 * 24 * 3600_000);
    const ochoDias = new Date(ahora.getTime() + 8 * 24 * 3600_000);
    expect(service.copiaDe(seisDias)).toEqual(ahora);
    expect(service.copiaDe(ochoDias)).toBeNull();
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
    const service = TestBed.inject(DatosSinConexionService);
    service.apuntarRespuesta(ahora);

    await service.borrar();

    const urls = (caches as unknown as { urls: (nombre: string) => string[] }).urls;
    expect(urls('ngsw:/:1:data:lecturas:cache')).toEqual([]);
    expect(urls('ngsw:/:db:1:data:lecturas:lru')).toEqual([]);
    expect(urls('ngsw:/:db:1:data:lecturas:age')).toEqual([]);
    expect(urls('ngsw:/:abc123:assets:app:cache')).toEqual(['https://pc.example/main.js']);
    expect(urls('otra-cache')).toEqual(['https://pc.example/otra']);
    expect(service.ultimaRespuesta()).toBeNull();
    expect(localStorage.getItem(CLAVE_ULTIMA_RESPUESTA)).toBeNull();
  });

  it('sin Cache Storage (http sin cifrar, navegador viejo) borrar no falla', async () => {
    vi.stubGlobal('caches', undefined);
    const service = TestBed.inject(DatosSinConexionService);

    await expect(service.borrar()).resolves.toBeUndefined();
  });
});
