import { Config, Filesystem, Generator } from '@angular/service-worker/config';
import configuracion from '../ngsw-config.json';

// Qué guarda el service worker del móvil para verse sin el PC (F12-PLAN.md, 4.6): solo estas lecturas.
// El generador de Angular no ancla los patrones (`/api/candidaturas` valdría también para
// `/api/candidaturas/7/envios`), por eso en ngsw-config.json llevan un `$` al final, que pasa tal cual
// a la expresión regular. Aquí se compila igual que en el build y se prueba con URLs de verdad.
const ORIGEN = 'https://radar-pc.example.ts.net';

interface Manifiesto {
  dataGroups: { name: string; patterns: string[] }[];
  navigationUrls: { positive: boolean; regex: string }[];
}

async function compilar(): Promise<Manifiesto> {
  const sinArchivos: Filesystem = {
    list: async () => [],
    read: async () => '',
    hash: async () => '',
    write: async () => undefined,
  };
  const generador = new Generator(sinArchivos, '/');
  return (await generador.process(configuracion as Config)) as unknown as Manifiesto;
}

describe('ngsw-config.json', () => {
  let manifiesto: Manifiesto;

  beforeAll(async () => (manifiesto = await compilar()));

  function seGuarda(ruta: string): boolean {
    return manifiesto.dataGroups.some((grupo) =>
      grupo.patterns.some((patron) => new RegExp(patron).test(`${ORIGEN}${ruta}`)),
    );
  }

  function daLaApp(ruta: string): boolean {
    const incluida = manifiesto.navigationUrls.filter((url) => url.positive);
    const excluida = manifiesto.navigationUrls.filter((url) => !url.positive);
    return (
      incluida.some((url) => new RegExp(url.regex).test(ruta)) &&
      !excluida.some((url) => new RegExp(url.regex).test(ruta))
    );
  }

  it('guarda Hoy, el tablero (con y sin filtro), las fichas y las estadísticas', () => {
    for (const ruta of [
      '/api/panel/hoy',
      '/api/candidaturas',
      '/api/candidaturas?estado=Enviada&texto=analista',
      '/api/candidaturas/7',
      '/api/estadisticas',
    ]) {
      expect(seGuarda(ruta), ruta).toBe(true);
    }
  });

  it('no guarda nada más de la API: envíos, preparaciones, documentos, perfil, el estado del PC...', () => {
    for (const ruta of [
      '/api/sistema/info',
      '/api/candidaturas/7/envios',
      '/api/candidaturas/7/envios/canales',
      '/api/candidaturas/7/preparaciones',
      '/api/candidaturas/7/documentos',
      '/api/documentos/3/archivo',
      '/api/envios/5',
      '/api/perfil',
      '/api/perfil/respuestas',
      '/api/movil/dispositivos',
      '/api/correo/estado',
      '/api/agentes/estado',
      '/api/rastreos',
      '/api/recordatorios/4',
      '/api/panel/hoy/otra',
      '/api/estadisticas/otra',
      '/health',
    ]) {
      expect(seGuarda(ruta), ruta).toBe(false);
    }
  });

  it('las rutas de la app abren la app, y /api y /health nunca (el visor del PDF, enlaces)', () => {
    for (const ruta of ['/', '/tablero', '/candidaturas/7', '/vincular']) {
      expect(daLaApp(ruta), ruta).toBe(true);
    }
    for (const ruta of [
      '/api',
      '/api/documentos/3/archivo',
      '/api/candidaturas',
      '/health',
      '/scalar',
    ]) {
      expect(daLaApp(ruta), ruta).toBe(false);
    }
  });

  it('las lecturas se dan de la red primero y se guardan como mucho 7 días', () => {
    const [lecturas] = configuracion.dataGroups;

    expect(configuracion.dataGroups).toHaveLength(1);
    expect(lecturas.cacheConfig).toMatchObject({
      strategy: 'freshness',
      timeout: '10s',
      maxAge: '7d',
    });
  });
});
