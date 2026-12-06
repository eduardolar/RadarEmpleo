import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CLAVE_TOKEN_MOVIL } from '../../../movil/services/movil.service';
import { horaMadrid } from '../../../shared/utils/fechas-madrid';
import {
  CLAVE_ULTIMA_RESPUESTA,
  DatosSinConexionService,
} from '../../services/datos-sin-conexion.service';
import { crearSistemaInfo } from '../../utils/sistema-de-prueba';
import { EstadoApi } from './estado-api';

describe('EstadoApi', () => {
  let fixture: ComponentFixture<EstadoApi>;
  let http: HttpTestingController;

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function limpiar(texto: string | null | undefined): string {
    return texto?.replace(/\s+/g, ' ').trim() ?? '';
  }

  function texto(): string {
    return limpiar(elemento().textContent);
  }

  function region(): HTMLElement | null {
    return elemento().querySelector('[role="status"]');
  }

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [EstadoApi],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(EstadoApi);
    await fixture.whenStable();
  });

  afterEach(() => http.verify());

  it('avisa de que está comprobando mientras espera a la API', () => {
    http.expectOne('/api/sistema/info');

    expect(texto()).toContain('Comprobando la conexión');
  });

  it('muestra «Conectado · modo Local» cuando la API responde', async () => {
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await fixture.whenStable();

    expect(texto()).toBe('Conectado · modo Local');
  });

  it('anuncia todos los estados en la misma región role="status"', async () => {
    const regionInicial = region();
    expect(regionInicial?.getAttribute('aria-live')).toBe('polite');
    expect(limpiar(regionInicial?.textContent)).toContain('Comprobando');

    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(region()).toBe(regionInicial);
    expect(limpiar(regionInicial?.textContent)).toBe('No se puede conectar con RadarEmpleo');
    expect(elemento().querySelectorAll('[role]')).toHaveLength(1);
  });

  it('muestra que no se puede conectar y deja reintentar cuando la API falla', async () => {
    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(texto()).toContain('No se puede conectar con RadarEmpleo');

    const reintentar = elemento().querySelector('button');
    expect(reintentar?.textContent?.trim()).toBe('Reintentar');
    // Fuera de la región: si no, el lector de pantalla leería «Reintentar» en cada aviso
    expect(region()?.contains(reintentar)).toBe(false);

    reintentar?.click();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ modo: 'Demo' }));
    await fixture.whenStable();

    expect(texto()).toBe('Conectado · modo Demo');
  });

  it('lleva el foco al indicador al pulsar «Reintentar» (el botón desaparece)', async () => {
    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));
    await fixture.whenStable();

    const reintentar = elemento().querySelector('button')!;
    reintentar.focus();
    reintentar.click();
    await fixture.whenStable();

    expect(elemento().querySelector('button')).toBeNull();
    expect(document.activeElement).toBe(region());

    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await fixture.whenStable();

    expect(document.activeElement).toBe(region());
  });

  it('no vuelve a preguntar ni a mostrar «Comprobando» si la API ya estaba conectada', async () => {
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    fixture.destroy();

    // Como al salir de Hoy y volver: el servicio es el mismo y el componente, uno nuevo
    fixture = TestBed.createComponent(EstadoApi);
    await fixture.whenStable();

    http.expectNone('/api/sistema/info');
    expect(texto()).toBe('Conectado · modo Local');
  });
});

describe('EstadoApi sin conexión, con lo guardado para verse sin el PC (F12)', () => {
  let http: HttpTestingController;

  async function crear(token: string | null): Promise<ComponentFixture<EstadoApi>> {
    localStorage.clear();
    if (token !== null) {
      localStorage.setItem(CLAVE_TOKEN_MOVIL, token);
    }
    TestBed.configureTestingModule({
      imports: [EstadoApi],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(EstadoApi);
    await fixture.whenStable();
    return fixture;
  }

  async function fallar(fixture: ComponentFixture<EstadoApi>): Promise<string> {
    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));
    await fixture.whenStable();
    const region = (fixture.nativeElement as HTMLElement).querySelector('[role="status"]');
    return region?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  }

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('en un móvil vinculado dice que el PC no responde', async () => {
    const fixture = await crear('codigo-de-acceso');

    expect(await fallar(fixture)).toBe('El PC no responde');
  });

  it('con el service worker y una respuesta anterior, dice de qué hora es lo que se ve', async () => {
    const fixture = await crear('codigo-de-acceso');
    const datos = TestBed.inject(DatosSinConexionService);
    vi.spyOn(datos, 'conServiceWorker').mockReturnValue(true);
    const antes = new Date(Date.now() - 60_000);
    datos.apuntarRespuesta(antes);

    const texto = await fallar(fixture);

    expect(texto).toMatch(/^El PC no responde\. Lo que ves es de/);
    expect(texto).toContain(`las ${horaMadrid(antes)}.`);
  });

  it('sin service worker (ng serve, la demo) no promete nada guardado', async () => {
    const fixture = await crear(null);
    TestBed.inject(DatosSinConexionService).apuntarRespuesta(new Date());

    expect(await fallar(fixture)).toBe('No se puede conectar con RadarEmpleo');
  });

  it('una respuesta buena apunta la hora para la próxima vez', async () => {
    const fixture = await crear(null);
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await fixture.whenStable();

    expect(TestBed.inject(DatosSinConexionService).ultimaRespuesta()).not.toBeNull();
    expect(localStorage.getItem(CLAVE_ULTIMA_RESPUESTA)).not.toBeNull();
  });
});
