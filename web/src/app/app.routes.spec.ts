import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { Title } from '@angular/platform-browser';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { INTERVALO_SEGUIMIENTO_MS } from './agentes/services/agentes.service';
import { crearEstadoAgentes } from './agentes/utils/ejecucion-de-prueba';
import { routes } from './app.routes';
import { CARGAR_AVISOS_PREPARACION } from './layout/utils/cargar-avisos-preparacion';
import { crearDetalle } from './candidaturas/utils/candidatura-de-prueba';
import { crearSistemaInfo } from './core/utils/sistema-de-prueba';
import { crearEstadoCorreo } from './correo/utils/estado-correo-de-prueba';
import { crearVista } from './importacion/utils/importacion-de-prueba';
import { crearPerfil } from './perfil/utils/perfil-de-prueba';
import { crearPreparacion } from './preparaciones/utils/preparacion-de-prueba';
import { crearPanel } from './recordatorios/utils/recordatorio-de-prueba';
import { AvisosService } from './shared/services/avisos.service';

describe('Navegación', () => {
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(false) }));
    TestBed.configureTestingModule({
      providers: [
        // Igual que en app.config.ts: sin esto, la ficha no recibe el id de la ruta
        provideRouter(routes, withComponentInputBinding()),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
        // El aviso de las preparaciones pregunta por su cuenta al arrancar: tiene sus propios tests
        { provide: CARGAR_AVISOS_PREPARACION, useValue: () => new Promise(() => {}) },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  // Hoy lleva el indicador de la API, que pregunta al entrar, y pide su panel
  function responderHoy(): void {
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    http.expectOne('/api/panel/hoy').flush(crearPanel());
  }

  // Rastreos busca informes nuevos al entrar y después pide la lista. Pide también las candidaturas,
  // para avisar de ofertas que ya pueden estar en el tablero, y, si aún no se sabe, si hay agentes
  // (para «Lanzar rastreo»)
  function responderRastreos(): void {
    http.match('/api/sistema/info').forEach((p) => p.flush(crearSistemaInfo()));
    http.expectOne('/api/candidaturas').flush([]);
    http.expectOne('/api/rastreos/escanear').flush({
      rastreosNuevos: 0,
      rastreosActualizados: 0,
      ofertasNuevas: 0,
      yaEnElTablero: 0,
      lineasSinLeer: 0,
      avisos: [],
    });
    http.expectOne('/api/rastreos').flush([]);
  }

  // Más pregunta a /api/sistema/info si hay agentes, para enseñar su tarjeta
  async function abrirMas(agentesDisponibles = false): Promise<RouterTestingHarness> {
    const harness = await RouterTestingHarness.create('/mas');
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles }));
    await harness.fixture.whenStable();
    return harness;
  }

  it('«/» redirige a «/inicio» y su enlace lleva aria-current="page"', async () => {
    const harness = await RouterTestingHarness.create('/');
    responderHoy();

    expect(TestBed.inject(Router).url).toBe('/inicio');
    expect(TestBed.inject(Title).getTitle()).toBe('Inicio · RadarEmpleo');

    // Uno en el menú lateral y otro en la barra inferior: cada uno se oculta por CSS según el ancho
    const activos = harness.routeNativeElement!.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/inicio'));
    activos.forEach((enlace) => expect(enlace.textContent).toContain('Inicio'));
  });

  it('los enlaces viejos a «/hoy» llevan a «/inicio» con sus filtros y su elegido', async () => {
    await RouterTestingHarness.create('/hoy?tipo=Entrevista&dia=2026-11-18&ver=12');
    responderHoy();

    expect(TestBed.inject(Router).url).toBe('/inicio?tipo=Entrevista&dia=2026-11-18&ver=12');
  });

  it('/candidaturas/1 abre esa ficha y resalta Tablero en el menú y en la barra', async () => {
    const harness = await RouterTestingHarness.create('/candidaturas/1');

    http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, puesto: 'Dev de la ficha' }));
    // La ficha pregunta si hay agentes, para ofrecer analizar el encaje
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await harness.fixture.whenStable();
    // Y los envíos, para el panel del correo
    http.expectOne('/api/candidaturas/1/envios').flush([]);

    const pagina = harness.routeNativeElement!;
    expect(pagina.querySelector('h1')?.textContent).toContain('Dev de la ficha');
    const activos = pagina.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/tablero'));
    // Marcada con el fondo gris y la barra de lima en el menú lateral, y en lima en la barra inferior
    expect(activos[0].classList.contains('bg-tinta')).toBe(true);
    expect(activos[1].classList.contains('text-fosforito')).toBe(true);
  });

  it('al salir de la ficha, Tablero deja de estar resaltado', async () => {
    const harness = await RouterTestingHarness.create('/candidaturas/1');
    http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1 }));
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await harness.fixture.whenStable();
    http.expectOne('/api/candidaturas/1/envios').flush([]);

    await harness.navigateByUrl('/rastreos');
    responderRastreos();

    const activos = harness.routeNativeElement!.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/rastreos'));
  });

  it('desde Más se llega a la importación, que resalta Más y pide la vista previa', async () => {
    const harness = await abrirMas();
    const pagina = harness.routeNativeElement!;

    pagina.querySelector<HTMLAnchorElement>('main a[href="/importacion"]')!.click();
    await harness.fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe('/importacion');
    expect(TestBed.inject(Title).getTitle()).toBe('Importar del registro · RadarEmpleo');
    http.expectOne('/api/importacion/tabla/previsualizar').flush(crearVista());
    await harness.fixture.whenStable();

    expect(pagina.querySelector('h1')?.textContent).toContain('Importar del registro');
    const activos = pagina.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/mas'));
  });

  it('desde Más se llega al perfil, que resalta Más y lo pide', async () => {
    const harness = await abrirMas();
    const pagina = harness.routeNativeElement!;

    pagina.querySelector<HTMLAnchorElement>('main a[href="/perfil"]')!.click();
    await harness.fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe('/perfil');
    expect(TestBed.inject(Title).getTitle()).toBe('Perfil y filtros · RadarEmpleo');
    http.expectOne('/api/perfil').flush(crearPerfil());
    await harness.fixture.whenStable();

    expect(pagina.querySelector('h1')?.textContent).toContain('Perfil y filtros');
    expect(pagina.querySelector('details[open] summary')?.textContent).toContain(
      'Filtros de búsqueda',
    );
    const activos = pagina.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/mas'));
  });

  it('desde Más se llega a las estadísticas, que resaltan Más y las piden', async () => {
    const harness = await abrirMas();
    const pagina = harness.routeNativeElement!;

    pagina.querySelector<HTMLAnchorElement>('main a[href="/estadisticas"]')!.click();
    await harness.fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe('/estadisticas');
    expect(TestBed.inject(Title).getTitle()).toBe('Estadísticas · RadarEmpleo');
    http.expectOne('/api/estadisticas').flush({
      total: 0,
      porEstado: [],
      enviadasPorSemana: [],
      respuesta: { enviadas: 0, conRespuesta: 0, porcentaje: null, diasMedios: null, casosDias: 0 },
      motivosDescarte: [],
    });
    await harness.fixture.whenStable();

    expect(pagina.querySelector('h1')?.textContent).toContain('Estadísticas');
    const activos = pagina.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/mas'));
  });

  it('desde Más se llega a los ajustes, que resaltan Más', async () => {
    const harness = await abrirMas();
    const pagina = harness.routeNativeElement!;

    pagina.querySelector<HTMLAnchorElement>('main a[href="/ajustes"]')!.click();
    // whenStable espera a que acabe la navegación (con la descarga de Ajustes), y los bloques del correo
    // y del móvil piden su estado al crearse. Un waitFor de 1 s se rendía antes con el PC cargado
    await harness.fixture.whenStable();
    http.expectOne('/api/correo/estado').flush(crearEstadoCorreo());
    http.expectOne('/api/movil/configuracion').flush({ direccionRemota: null });
    http.expectOne('/api/movil/dispositivos').flush([]);
    await harness.fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe('/ajustes');
    expect(TestBed.inject(Title).getTitle()).toBe('Ajustes · RadarEmpleo');
    // Más ya la pidió: Ajustes no la repite

    expect(pagina.querySelector('h1')?.textContent).toContain('Ajustes');
    expect(pagina.textContent).toContain('Apagados');
    const activos = pagina.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/mas'));
  });

  it('/vincular abre fuera del layout: sin menú y sin pedir nada a la API', async () => {
    const harness = await RouterTestingHarness.create('/vincular');

    expect(TestBed.inject(Title).getTitle()).toBe('Vincular este móvil · RadarEmpleo');
    const pagina = harness.routeNativeElement!;
    expect(pagina.querySelector('h1')?.textContent).toContain('Vincular este móvil');
    expect(pagina.querySelector('app-menu-lateral, app-barra-inferior')).toBeNull();
  });

  it('sin agentes, Más no enseña su tarjeta', async () => {
    const harness = await abrirMas();

    expect(harness.routeNativeElement!.querySelector('main a[href="/agentes"]')).toBeNull();
  });

  it('con agentes, desde Más se llega a los agentes, que resaltan Más y piden la lista y el uso', async () => {
    const harness = await abrirMas(true);
    const pagina = harness.routeNativeElement!;

    pagina.querySelector<HTMLAnchorElement>('main a[href="/agentes"]')!.click();
    await harness.fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe('/agentes');
    expect(TestBed.inject(Title).getTitle()).toBe('Agentes · RadarEmpleo');
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    http.expectOne((r) => r.url === '/api/agentes/ejecuciones').flush([]);
    await harness.fixture.whenStable();

    expect(pagina.querySelector('h1')?.textContent).toContain('Agentes de Claude');
    const activos = pagina.querySelectorAll('a[aria-current="page"]');
    expect(activos).toHaveLength(2);
    activos.forEach((enlace) => expect(enlace.getAttribute('href')).toBe('/mas'));
  });

  it('salir del perfil con una sección a medio editar pregunta y se queda si no se confirma', async () => {
    const harness = await RouterTestingHarness.create('/perfil');
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true }));
    await harness.fixture.whenStable();
    // Editable: «Mejorar el perfil con Claude» pide la última tanda y si hay agentes
    http
      .expectOne('/api/perfil/propuestas')
      .flush({ detail: 'No hay.' }, { status: 404, statusText: 'Not Found' });
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    const pagina = harness.routeNativeElement!;
    pagina.querySelector<HTMLButtonElement>('#editar-seccion-0')!.click();
    await harness.fixture.whenStable();
    const cuadro = pagina.querySelector('textarea')!;
    cuadro.value = '- Híbrido';
    cuadro.dispatchEvent(new Event('input'));

    const navegado = await TestBed.inject(Router).navigateByUrl('/mas');

    expect(abrirDialogo).toHaveBeenCalledTimes(1);
    expect(navegado).toBe(false);
    expect(TestBed.inject(Router).url).toBe('/perfil');
  });

  describe('salir de Apuntar', () => {
    // Apuntar no pregunta por el modo, pero el layout sí (para el aviso de la demo)
    async function abrirApuntar(): Promise<RouterTestingHarness> {
      const harness = await RouterTestingHarness.create('/apuntar');
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
      return harness;
    }

    async function apuntarConAlgoEscrito(): Promise<void> {
      const harness = await abrirApuntar();
      const empresa = harness.routeNativeElement!.querySelector<HTMLInputElement>(
        '[formcontrolname="empresa"]',
      )!;
      empresa.value = 'Acme';
      empresa.dispatchEvent(new Event('input'));
    }

    it('con algo escrito pregunta y se queda si no se confirma', async () => {
      await apuntarConAlgoEscrito();

      const navegado = await TestBed.inject(Router).navigateByUrl('/rastreos');

      expect(abrirDialogo).toHaveBeenCalledTimes(1);
      expect(navegado).toBe(false);
      expect(TestBed.inject(Router).url).toBe('/apuntar');
    });

    it('sale si se confirma', async () => {
      await apuntarConAlgoEscrito();
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });

      await TestBed.inject(Router).navigateByUrl('/rastreos');
      responderRastreos();

      expect(TestBed.inject(Router).url).toBe('/rastreos');
    });

    it('sin nada escrito sale sin preguntar', async () => {
      await abrirApuntar();

      await TestBed.inject(Router).navigateByUrl('/rastreos');
      responderRastreos();

      expect(abrirDialogo).not.toHaveBeenCalled();
      expect(TestBed.inject(Router).url).toBe('/rastreos');
    });
  });

  it('lleva el foco a <main> al cambiar de página, pero no en la primera carga', async () => {
    const harness = await RouterTestingHarness.create('/inicio');
    responderHoy();

    expect(document.activeElement?.id).not.toBe('principal');

    await harness.navigateByUrl('/tablero');
    // El tablero pide la lista al entrar
    http.expectOne('/api/candidaturas').flush([]);

    expect(document.activeElement?.id).toBe('principal');
    expect(
      harness.routeNativeElement!.querySelector('a[aria-current="page"]')?.getAttribute('href'),
    ).toBe('/tablero');
  });
});

describe('Navegación con el aviso de las preparaciones de verdad', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes, withComponentInputBinding()),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('al arrancar retoma las activas de todas las candidaturas y avisa con la empresa al terminar', async () => {
    const suelto = vi.spyOn(TestBed.inject(AvisosService), 'suelto').mockImplementation(() => {});
    const harness = await RouterTestingHarness.create('/mas');
    // Más y el aviso preguntan a la vez si hay agentes: con uno basta
    http
      .match('/api/sistema/info')
      .forEach((p) => p.flush(crearSistemaInfo({ agentesDisponibles: true })));

    await vi
      .waitFor(() => http.expectOne('/api/preparaciones?activas=true'), { timeout: 5000 })
      .then((peticion) =>
        peticion.flush([crearPreparacion({ id: 4, candidaturaId: 12, estado: 'Revisando' })]),
      );
    http.expectOne('/api/candidaturas/12').flush(crearDetalle({ id: 12, empresa: 'Acme' }));
    vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne('/api/preparaciones/4').flush(
      crearPreparacion({
        id: 4,
        candidaturaId: 12,
        estado: 'Lista',
        fechaEstado: '2026-12-01T10:05:00Z',
      }),
    );
    await harness.fixture.whenStable();

    expect(suelto).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({
        clave: 'preparacion:12',
        mensaje: 'El CV y la carta para Acme están listos y revisados sin fallos.',
        tono: 'neutro',
      }),
    );
  });
});
