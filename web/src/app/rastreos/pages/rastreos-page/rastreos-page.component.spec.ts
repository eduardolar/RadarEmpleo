import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import { INTERVALO_SEGUIMIENTO_MS } from '../../../agentes/services/agentes.service';
import { crearEjecucion, crearEstadoAgentes } from '../../../agentes/utils/ejecucion-de-prueba';
import { NBSP } from '../../../agentes/utils/textos-ejecucion';
import { CandidaturaResumen } from '../../../candidaturas/interfaces/candidatura.interface';
import { crearResumen } from '../../../candidaturas/utils/candidatura-de-prueba';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { RastreoResumen } from '../../interfaces/rastreo.interface';
import { AccionAviso, AvisosService } from '../../../shared/services/avisos.service';
import {
  OfertaRastreo,
  RastreoDetalle,
  ResultadoEscaneo,
} from '../../interfaces/rastreo.interface';
import { textoEscaneo } from '../../utils/resumen-escaneo';
import { CLAVE_TAREA_ABIERTA, RastreosService } from '../../services/rastreos.service';
import {
  crearDetalleRastreo,
  crearOferta,
  crearRastreo,
  crearResultadoEscaneo,
} from '../../utils/rastreo-de-prueba';
import RastreosPageComponent from './rastreos-page.component';

describe('RastreosPageComponent', () => {
  let fixture: ComponentFixture<RastreosPageComponent>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };

  const DETALLE = crearDetalleRastreo({
    id: 1,
    total: 3,
    pendientes: 1,
    informe: '- **Alto · Acme — Backend** https://ejemplo.com/ofertas/1',
    ofertas: [
      crearOferta({ id: 10, linea: 1, empresa: 'Acme', puesto: 'Backend' }),
      crearOferta({ id: 11, linea: 2, estado: 'Convertida', candidaturaId: 5, puesto: 'Front' }),
      crearOferta({ id: 12, linea: 3, estado: 'Ignorada', puesto: 'Camarero' }),
    ],
  });

  /** Con `conAgentes`, /api/sistema/info se queda sin responder: lo responde quien lo pide */
  async function crear(conAgentes = false): Promise<void> {
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [RastreosPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(RastreosPageComponent);
    await fixture.whenStable();
    if (!conAgentes) {
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    }
  }

  async function abrir(
    resultado: ResultadoEscaneo = crearResultadoEscaneo(),
    detalle: RastreoDetalle | null = DETALLE,
    candidaturas: CandidaturaResumen[] = [],
  ): Promise<HTMLElement> {
    await crear();

    http.expectOne('/api/candidaturas').flush(candidaturas);
    http.expectOne('/api/rastreos/escanear').flush(resultado);
    http.expectOne('/api/rastreos').flush(detalle ? [crearRastreo({ id: detalle.id })] : []);
    if (detalle) {
      http.expectOne(`/api/rastreos/${detalle.id}`).flush(detalle);
    }
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
    sessionStorage.clear();
  });

  function boton(elemento: HTMLElement, texto: string): HTMLButtonElement {
    return [...elemento.querySelectorAll('button')].find((b) => b.textContent?.includes(texto))!;
  }

  it('al entrar busca informes nuevos y abre el más reciente con su informe y sus ofertas', async () => {
    const elemento = await abrir(crearResultadoEscaneo({ ofertasNuevas: 3, lineasSinLeer: 2 }));

    expect(elemento.querySelector('[role="status"]')?.textContent).toContain(
      'Hay 3 ofertas nuevas.',
    );
    expect(elemento.textContent).toContain('2 líneas de los informes');
    expect(elemento.querySelector('app-informe-rastreo li')?.textContent).toContain(
      'Acme — Backend',
    );
    expect(elemento.querySelectorAll('app-tarjeta-oferta')).toHaveLength(3);
    expect(elemento.textContent).toContain('Ya en el tablero (1)');
  });

  it('las ignoradas van plegadas al final', async () => {
    const elemento = await abrir();

    const plegadas = elemento.querySelector('section[aria-labelledby="titulo-ofertas"] details')!;
    expect(plegadas.hasAttribute('open')).toBe(false);
    expect(plegadas.querySelector('summary')?.textContent).toContain('No me interesan (1)');
    expect(plegadas.textContent).toContain('Camarero');
  });

  it('«Pasar al tablero» avisa con «Abrir ficha», que lleva a la candidatura', async () => {
    const elemento = await abrir();
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    boton(elemento, 'Pasar al tablero').click();
    http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
      oferta: crearOferta({ id: 10, linea: 1, estado: 'Convertida', candidaturaId: 40 }),
      candidaturaId: 40,
      yaExistia: false,
    });

    expect(avisos.exito).toHaveBeenCalledWith('Añadida al tablero.', expect.anything());
    const accion = avisos.exito.mock.calls[0][1] as AccionAviso;
    expect(accion.texto).toBe('Abrir ficha');
    accion.alPulsar();
    expect(navegar).toHaveBeenCalledWith(['/candidaturas', 40]);
  });

  it('si ya estaba en el tablero, lo dice', async () => {
    const elemento = await abrir();

    boton(elemento, 'Pasar al tablero').click();
    http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
      oferta: crearOferta({ id: 10, estado: 'Convertida', candidaturaId: 5 }),
      candidaturaId: 5,
      yaExistia: true,
    });

    expect(avisos.exito).toHaveBeenCalledWith('Ya estaba en el tablero.', expect.anything());
  });

  it('un error al pasarla al tablero se enseña como aviso', async () => {
    const elemento = await abrir();

    boton(elemento, 'Pasar al tablero').click();
    http
      .expectOne('/api/rastreos/ofertas/10/detectar')
      .flush({ detail: 'No se ha podido.' }, { status: 409, statusText: 'Conflict' });

    expect(avisos.error).toHaveBeenCalledWith('No se ha podido.');
  });

  it('«No me interesa» la manda a las plegadas', async () => {
    const elemento = await abrir();

    boton(elemento, 'No me interesa').click();
    await fixture.whenStable();

    expect(
      elemento.querySelector('section[aria-labelledby="titulo-ofertas"] details summary')
        ?.textContent,
    ).toContain('No me interesan (2)');
    http
      .expectOne('/api/rastreos/ofertas/10/ignorar')
      .flush(crearOferta({ id: 10, linea: 1, estado: 'Ignorada' }));
  });

  it('«Actualizar» escanea otra vez y, mientras, dice «Actualizando…»', async () => {
    const elemento = await abrir();

    boton(elemento, 'Actualizar').click();
    await fixture.whenStable();
    expect(boton(elemento, 'Actualizando…').getAttribute('aria-disabled')).toBe('true');

    http.expectOne('/api/candidaturas').flush([]);
    http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
    http.expectOne('/api/rastreos').flush([crearRastreo({ id: 1 })]);
    http.expectOne('/api/rastreos/1').flush(DETALLE);
  });

  it('sin ofertas nuevas no dice «No hay nada nuevo.» si el rastreo abierto tiene ofertas por mirar', async () => {
    const elemento = await abrir();

    expect(elemento.querySelectorAll('app-tarjeta-oferta').length).toBeGreaterThan(0);
    expect(elemento.textContent).not.toContain('No hay nada nuevo.');
  });

  it('sin ofertas nuevas ni nada por mirar, sí dice «No hay nada nuevo.»', async () => {
    const elemento = await abrir(
      crearResultadoEscaneo(),
      crearDetalleRastreo({ id: 1, ofertas: [crearOferta({ estado: 'Ignorada' })] }),
    );

    expect(elemento.querySelector('[role="status"]')?.textContent).toContain('No hay nada nuevo.');
  });

  it('sin rastreos lo explica', async () => {
    const elemento = await abrir(crearResultadoEscaneo(), null);

    expect(elemento.textContent).toContain('Todavía no hay rastreos.');
    expect(elemento.textContent).toContain(
      'Cuando Claude haga un rastreo desde tu PC, saldrá aquí.',
    );
    expect(elemento.querySelector('mat-select')).toBeNull();
  });

  it('las apartadas por la app van en su grupo, abierto y con su motivo, aparte de «No me interesan»', async () => {
    const motivo = 'Su enlace no es de un portal de la lista: compruébalo antes de abrirlo.';
    const elemento = await abrir(
      crearResultadoEscaneo(),
      crearDetalleRastreo({
        id: 1,
        ofertas: [
          crearOferta({ id: 10, linea: 1 }),
          crearOferta({ id: 11, linea: 2, estado: 'Ignorada', puesto: 'Camarero' }),
          crearOferta({
            id: 12,
            linea: 3,
            estado: 'Ignorada',
            puesto: 'Backend raro',
            motivoApartada: motivo,
          }),
        ],
      }),
    );

    const [apartadas, ignoradas] = [
      ...elemento.querySelectorAll('section[aria-labelledby="titulo-ofertas"] details'),
    ];
    expect(apartadas.querySelector('summary')?.textContent).toContain(
      'Apartadas para que las revises (1)',
    );
    expect(apartadas.hasAttribute('open')).toBe(true);
    expect(apartadas.textContent).toContain('Backend raro');
    expect(apartadas.textContent).toContain(motivo);
    expect(ignoradas.querySelector('summary')?.textContent).toContain('No me interesan (1)');
    expect(ignoradas.hasAttribute('open')).toBe(false);
    expect(ignoradas.textContent).not.toContain('Backend raro');
  });

  it('si no encuentra la carpeta, lo dice y enseña lo leído otras veces', async () => {
    await crear();

    http.expectOne('/api/candidaturas').flush([]);
    http
      .expectOne('/api/rastreos/escanear')
      .flush(
        { detail: 'No se encuentra la carpeta Curriculum.' },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne('/api/rastreos').flush([crearRastreo({ id: 1 })]);
    http.expectOne('/api/rastreos/1').flush(DETALLE);
    await fixture.whenStable();

    const elemento = fixture.nativeElement as HTMLElement;
    expect(elemento.querySelector('[role="alert"]')?.textContent).toContain(
      'No se encuentra la carpeta Curriculum.',
    );
    expect(elemento.querySelectorAll('app-tarjeta-oferta')).toHaveLength(3);
  });

  it('la pasada al tablero se queda en su sitio con «En el tablero · Abrir ficha»', async () => {
    const elemento = await abrir();

    boton(elemento, 'Pasar al tablero').click();
    http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
      oferta: crearOferta({
        id: 10,
        linea: 1,
        empresa: 'Acme',
        puesto: 'Backend',
        estado: 'Convertida',
        candidaturaId: 40,
      }),
      candidaturaId: 40,
      yaExistia: false,
    });
    await fixture.whenStable();

    const primera = elemento.querySelector('app-tarjeta-oferta')!;
    expect(primera.textContent).toContain('Backend');
    expect(primera.querySelector('a[href="/candidaturas/40"]')?.textContent).toContain(
      'Abrir ficha',
    );
    // Sigue arriba: el grupo de abajo no crece
    expect(elemento.textContent).toContain('Ya en el tablero (1)');
    expect(elemento.textContent).toContain('Ya has mirado todas las ofertas de este rastreo.');
  });

  it('avisa si en el tablero hay una candidatura de la misma empresa (las del registro no tienen enlace)', async () => {
    const elemento = await abrir(crearResultadoEscaneo(), DETALLE, [
      crearResumen({
        id: 77,
        empresa: 'ACME, S.L.',
        puesto: 'Backend .NET',
        estado: 'Enviada',
        enlace: null,
      }),
      crearResumen({ id: 78, empresa: 'Globex', puesto: 'Front' }),
    ]);

    const tarjeta = elemento.querySelector('app-tarjeta-oferta')!;
    expect(tarjeta.textContent).toContain('Puede que ya la tengas.');
    expect(tarjeta.textContent).toContain('una candidatura de Acme');
    expect(tarjeta.querySelector('a[href="/candidaturas/77"]')?.textContent).toContain(
      'Backend .NET · Enviada',
    );
    expect(tarjeta.querySelector('a[href="/candidaturas/78"]')).toBeNull();
  });

  it('«No me interesan las que quedan» aparta todas las pendientes de una vez', async () => {
    const detalle = crearDetalleRastreo({
      id: 1,
      pendientes: 3,
      ofertas: [
        crearOferta({ id: 20, linea: 1, puesto: 'Uno' }),
        crearOferta({ id: 21, linea: 2, puesto: 'Dos' }),
        crearOferta({ id: 22, linea: 3, puesto: 'Tres' }),
      ],
    });
    const elemento = await abrir(crearResultadoEscaneo(), detalle);

    boton(elemento, 'No me interesan las que quedan (3)').click();
    for (const id of [20, 21, 22]) {
      http
        .expectOne(`/api/rastreos/ofertas/${id}/ignorar`)
        .flush(crearOferta({ id, linea: id - 19, estado: 'Ignorada' }));
    }
    await fixture.whenStable();

    expect(avisos.exito).toHaveBeenCalledWith('3 ofertas movidas a «No me interesan».');
    expect(elemento.textContent).toContain('No me interesan (3)');
    expect(boton(elemento, 'No me interesan las que quedan')).toBeUndefined();
  });

  it('con una sola pendiente no ofrece apartar «las que quedan»', async () => {
    const elemento = await abrir();

    expect(boton(elemento, 'No me interesan las que quedan')).toBeUndefined();
  });

  it('todo mirado: lleva al rastreo más reciente que aún tiene ofertas nuevas', async () => {
    await crear();

    http.expectOne('/api/candidaturas').flush([]);
    http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
    http
      .expectOne('/api/rastreos')
      .flush([
        crearRastreo({ id: 2, fecha: '2026-11-06', pendientes: 0 }),
        crearRastreo({ id: 1, fecha: '2026-10-30', pendientes: 3 }),
      ]);
    http.expectOne('/api/rastreos/2').flush(
      crearDetalleRastreo({
        id: 2,
        pendientes: 0,
        ofertas: [crearOferta({ id: 30, rastreoId: 2, estado: 'Ignorada' })],
      }),
    );
    await fixture.whenStable();
    const elemento = fixture.nativeElement as HTMLElement;

    expect(elemento.textContent).toContain('En el rastreo del 30/10 (viernes) quedan');
    expect(elemento.textContent).toContain('3 nuevas.');
    boton(elemento, 'Verlas').click();
    http.expectOne('/api/rastreos/1').flush(DETALLE);
  });

  it('un rastreo lanzado desde la app lo dice bajo el selector cerrado (a 390 px no cabe dentro) y en su opción', async () => {
    await crear();
    http.expectOne('/api/candidaturas').flush([]);
    http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
    http
      .expectOne('/api/rastreos')
      .flush([
        crearRastreo({ id: 1, origen: 'App', pendientes: 1 }),
        crearRastreo({ id: 3, fecha: '2026-10-30' }),
      ]);
    http.expectOne('/api/rastreos/1').flush(DETALLE);
    await fixture.whenStable();

    const elemento = fixture.nativeElement as HTMLElement;
    const cerrado = elemento.querySelector('.mat-mdc-select-value')!;
    expect(cerrado.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Rastreo del 06/11 (viernes) · 1 nueva',
    );
    expect(elemento.querySelector('mat-hint')?.textContent?.trim()).toBe('Lanzado desde la app');

    elemento.querySelector<HTMLElement>('.mat-mdc-select-trigger')!.click();
    await fixture.whenStable();
    const opciones = [...document.querySelectorAll('mat-option')].map((o) =>
      o.textContent?.replace(/\s+/g, ' ').trim(),
    );
    expect(opciones).toEqual([
      'Rastreo del 06/11 (viernes) · desde la app · 1 nueva',
      'Rastreo del 30/10 (viernes) · 1 nueva',
    ]);
  });

  describe('buscar ofertas nuevas con Claude', () => {
    const URL_EJECUCIONES = '/api/agentes/ejecuciones';
    const URL_LANZAR = '/api/agentes/rastreo';
    const AHORA = new Date('2026-11-23T10:01:20Z');
    /** Un temporizador que se programa dentro de otro corre 1 ms después: así llega el pintado */
    const MARGEN_PINTADO_MS = 1;
    const TEXTO_BOTON = 'Buscar ofertas nuevas con Claude';
    const AVISO =
      'Puede tardar hasta 30 min. Puedes seguir usando la app. Usa un poco de tu tope diario de Claude.';
    const RESUMEN = 'He traído 3 ofertas; 1 la he apartado por su enlace.';
    const SIN_NOVEDAD = textoEscaneo(crearResultadoEscaneo());

    const rastreo = (cambios: Partial<EjecucionAgente> = {}) =>
      crearEjecucion({
        id: 7,
        tarea: 'Rastreo',
        candidaturaId: null,
        candidatura: null,
        tiempoMaximoSegundos: 1800,
        ...cambios,
      });
    /** Terminado bien a las 09:55, seis minutos antes de AHORA */
    const terminado = (cambios: Partial<EjecucionAgente> = {}) =>
      rastreo({
        estado: 'Ok',
        inicio: '2026-11-23T09:45:00Z',
        fin: '2026-11-23T09:55:00Z',
        rastreoId: 2,
        resumen: RESUMEN,
        ...cambios,
      });
    const DOS = [
      crearRastreo({ id: 2, fecha: '2026-11-23', origen: 'App' }),
      crearRastreo({ id: 1 }),
    ];
    const DETALLE_NUEVO = crearDetalleRastreo({
      id: 2,
      fecha: '2026-11-23',
      origen: 'App',
      ofertas: [crearOferta({ id: 20, rastreoId: 2, empresa: 'Nueva SA' })],
    });

    const elemento = () => fixture.nativeElement as HTMLElement;
    const botonClaude = () =>
      [...elemento().querySelectorAll('button')].find((b) =>
        [TEXTO_BOTON, 'Empezando…', 'Claude está buscando…'].some((t) =>
          b.textContent?.includes(t),
        ),
      );
    const avisoBoton = () =>
      elemento()
        .querySelector(`#${botonClaude()!.getAttribute('aria-describedby')}`)
        ?.textContent?.trim();
    const desactivado = () => botonClaude()!.getAttribute('aria-disabled') === 'true';
    const tarjeta = () => elemento().querySelector('app-estado-ejecucion');
    const resumen = () => elemento().querySelector('.resumen-rastreo')?.textContent;
    const seleccionado = () => TestBed.inject(RastreosService).seleccionado();

    /** Con reloj simulado no se puede usar whenStable: el pintado espera también a un temporizador */
    async function pasan(ms: number): Promise<void> {
      await vi.advanceTimersByTimeAsync(ms);
    }

    /** Lo que pide la bandeja al entrar; abre el seleccionado o, si no hay, el primero de la lista */
    function responderBandeja(
      lista: RastreoResumen[],
      abierto = lista[0]?.id,
      ofertas = [crearOferta()],
    ): void {
      http.expectOne('/api/candidaturas').flush([]);
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http.expectOne('/api/rastreos').flush(lista);
      if (abierto !== undefined) {
        http
          .expectOne(`/api/rastreos/${abierto}`)
          .flush(crearDetalleRastreo({ id: abierto, ofertas }));
      }
    }

    /** El rastreo abierto ya mirado: con ofertas por mirar no saldría «No hay nada nuevo.» */
    const YA_MIRADAS = [crearOferta({ estado: 'Ignorada' })];

    function responderUltima(ultima: EjecucionAgente | null): void {
      const ultimas = http.expectOne((r) => r.url === URL_EJECUCIONES);
      expect(ultimas.request.params.toString()).toBe('tarea=Rastreo&limite=1');
      ultimas.flush(ultima ? [ultima] : []);
    }

    /** Como al entrar en frío (F5): la bandeja, /api/sistema/info, el estado y el último rastreo */
    async function conAgentes(
      ultima: EjecucionAgente | null = null,
      lista: RastreoResumen[] = [crearRastreo({ id: 1 })],
      ofertas?: OfertaRastreo[],
    ): Promise<void> {
      await crear(true);
      vi.useFakeTimers();
      vi.setSystemTime(AHORA);
      responderBandeja(lista, lista[0]?.id, ofertas);
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
      await pasan(0);
      http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
      responderUltima(ultima);
      await pasan(MARGEN_PINTADO_MS);
    }

    async function lanzar(): Promise<void> {
      botonClaude()!.click();
      const peticion = http.expectOne(URL_LANZAR);
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({});
      peticion.flush(rastreo());
      await pasan(MARGEN_PINTADO_MS);
    }

    async function seguimiento(id: number, respuesta: EjecucionAgente | null): Promise<void> {
      await pasan(INTERVALO_SEGUIMIENTO_MS);
      const peticion = http.expectOne(`${URL_EJECUCIONES}/${id}`);
      if (respuesta) {
        peticion.flush(respuesta);
      } else {
        peticion.flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
      }
      await pasan(MARGEN_PINTADO_MS);
    }

    /** El escaneo que pide la página al terminar bien, la lista con el nuevo y su detalle */
    async function responderRastreoNuevo(): Promise<void> {
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http.expectOne('/api/rastreos').flush(DOS);
      expect(seleccionado()).toBe(2);
      http.expectOne('/api/rastreos/2').flush(DETALLE_NUEVO);
      await pasan(MARGEN_PINTADO_MS);
    }

    it('sin agentes disponibles no sale el botón ni se pregunta nada a /api/agentes', async () => {
      await abrir();

      expect(botonClaude()).toBeUndefined();
      expect(tarjeta()).toBeNull();
      expect(boton(elemento(), 'Actualizar')).toBeDefined();
    });

    it('con agentes va con borde y antes que «Actualizar», con su aviso al lado, sin USD', async () => {
      await conAgentes();

      const claude = botonClaude()!;
      const actualizar = boton(elemento(), 'Actualizar');
      expect(claude.textContent?.trim()).toBe(TEXTO_BOTON);
      expect(claude.classList).toContain('mat-mdc-outlined-button');
      expect(
        claude.compareDocumentPosition(actualizar) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
      expect(avisoBoton()).toBe(AVISO);
      // El aviso va pegado a su botón, en el mismo bloque
      expect(claude.nextElementSibling?.id).toBe(claude.getAttribute('aria-describedby'));
      expect(elemento().textContent).not.toMatch(/USD|\$/);
      // El único relleno de la página sigue siendo «Pasar al tablero»
      const rellenos = [...elemento().querySelectorAll('.mat-mdc-unelevated-button')];
      expect(rellenos.map((b) => b.textContent?.trim())).toEqual(['Pasar al tablero']);
    });

    it('un doble clic no lanza dos: sale la tarjeta, con el foco, y el botón se queda desactivado', async () => {
      await conAgentes();

      botonClaude()!.click();
      botonClaude()!.click();
      const peticion = http.expectOne(URL_LANZAR);
      await pasan(MARGEN_PINTADO_MS);
      expect(botonClaude()!.textContent).toContain('Empezando…');
      peticion.flush(rastreo());
      await pasan(MARGEN_PINTADO_MS);

      expect(tarjeta()?.textContent).toContain('En cola');
      expect(tarjeta()!.contains(document.activeElement)).toBe(true);
      expect(botonClaude()!.textContent).toContain('Claude está buscando…');
      expect(desactivado()).toBe(true);
      // Con uno en marcha, otro clic tampoco lanza nada (lo comprueba http.verify)
      botonClaude()!.click();
    });

    it('al terminar bien pide la lista, abre el rastreo nuevo con el foco en sus ofertas y enseña el resumen', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(7, terminado({ fin: '2026-11-23T10:01:25Z' }));
      await responderRastreoNuevo();

      expect(elemento().querySelector('mat-hint')?.textContent).toContain('Lanzado desde la app');
      expect(elemento().querySelector('app-tarjeta-oferta')?.textContent).toContain('Nueva SA');
      expect(document.activeElement?.id).toBe('titulo-ofertas');
      expect(document.activeElement?.textContent).toContain('Ofertas (1)');
      expect(tarjeta()?.textContent).toContain('Hecha');
      expect(resumen()).toBe(RESUMEN);
      expect(botonClaude()!.textContent).toContain(TEXTO_BOTON);
      expect(desactivado()).toBe(false);
    });

    it('el aviso del escaneo no sale cuando lo pide el final del rastreo, y vuelve con «Actualizar»', async () => {
      await conAgentes(null, undefined, YA_MIRADAS);
      expect(elemento().textContent).toContain(SIN_NOVEDAD);
      await lanzar();
      await seguimiento(7, terminado({ fin: '2026-11-23T10:01:25Z' }));
      await responderRastreoNuevo();

      expect(elemento().textContent).not.toContain(SIN_NOVEDAD);

      // Entretanto se ha decidido la que traía: ya no queda nada por mirar
      boton(elemento(), 'Actualizar').click();
      http.expectOne('/api/candidaturas').flush([]);
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http.expectOne('/api/rastreos').flush(DOS);
      http.expectOne('/api/rastreos/2').flush({
        ...DETALLE_NUEVO,
        ofertas: [{ ...DETALLE_NUEVO.ofertas[0], estado: 'Ignorada' }],
      });
      await pasan(MARGEN_PINTADO_MS);

      expect(elemento().textContent).toContain(SIN_NOVEDAD);
    });

    it('al lanzar otro con la tarjeta ya a la vista, el foco va otra vez a la tarjeta, en ese momento', async () => {
      await conAgentes();
      await lanzar();
      await seguimiento(7, terminado({ fin: '2026-11-23T10:01:25Z' }));
      await responderRastreoNuevo();
      expect(document.activeElement?.id).toBe('titulo-ofertas');

      botonClaude()!.click();
      http.expectOne(URL_LANZAR).flush(rastreo({ id: 8 }));
      await pasan(MARGEN_PINTADO_MS);

      expect(tarjeta()?.textContent).toContain('En cola');
      expect(tarjeta()!.contains(document.activeElement)).toBe(true);
    });

    it('con líneas sin leer en el escaneo del final, sale solo ese aviso, sin «No hay nada nuevo.»', async () => {
      await conAgentes();
      await lanzar();
      await seguimiento(7, terminado({ fin: '2026-11-23T10:01:25Z' }));

      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo({ lineasSinLeer: 2 }));
      http.expectOne('/api/rastreos').flush(DOS);
      http.expectOne('/api/rastreos/2').flush(DETALLE_NUEVO);
      await pasan(MARGEN_PINTADO_MS);

      expect(elemento().textContent).toContain('2 líneas de los informes');
      expect(elemento().textContent).not.toContain(SIN_NOVEDAD);
    });

    it('mientras Claude espera en cola o busca, «No hay nada nuevo.» no sale; si no sale la tarea, vuelve', async () => {
      await conAgentes(null, undefined, YA_MIRADAS);
      expect(elemento().textContent).toContain(SIN_NOVEDAD);

      await lanzar();
      expect(tarjeta()?.textContent).toContain('En cola');
      expect(elemento().textContent).not.toContain(SIN_NOVEDAD);

      await seguimiento(7, rastreo({ estado: 'Error', error: 'Se acabó el tiempo.' }));
      expect(elemento().textContent).toContain(SIN_NOVEDAD);
    });

    it('tras una recarga (F5) antes de 10 min, el que ya se abrió no se vuelve a abrir', async () => {
      // Lo que dejó la visita anterior en la sesión de la pestaña
      sessionStorage.setItem(CLAVE_TAREA_ABIERTA, '7');
      await conAgentes(terminado(), [
        crearRastreo({ id: 5 }),
        crearRastreo({ id: 2, fecha: '2026-11-23', origen: 'App' }),
      ]);

      expect(seleccionado()).toBe(5);
      expect(tarjeta()).toBeNull();
    });

    it('si el escaneo del final del rastreo trae avisos o novedades, sí se enseñan', async () => {
      await conAgentes();
      await lanzar();
      await seguimiento(7, terminado({ fin: '2026-11-23T10:01:25Z' }));

      http
        .expectOne('/api/rastreos/escanear')
        .flush(crearResultadoEscaneo({ avisos: ['No he podido leer rastreo_2026-11-20.md.'] }));
      http.expectOne('/api/rastreos').flush(DOS);
      http.expectOne('/api/rastreos/2').flush(DETALLE_NUEVO);
      await pasan(MARGEN_PINTADO_MS);

      expect(elemento().textContent).toContain('No he podido leer rastreo_2026-11-20.md.');
    });

    it('el que termina con la página abierta se abre una sola vez: al volver no se lleva otra vez a él', async () => {
      await conAgentes();
      await lanzar();
      await seguimiento(7, terminado({ fin: '2026-11-23T10:01:25Z' }));
      await responderRastreoNuevo();

      // Eduardo elige otro, sale y vuelve antes de 10 min
      TestBed.inject(RastreosService).seleccionar(1);
      http.expectOne('/api/rastreos/1').flush(crearDetalleRastreo({ id: 1 }));
      fixture.destroy();
      fixture = TestBed.createComponent(RastreosPageComponent);
      await pasan(MARGEN_PINTADO_MS);
      responderBandeja(DOS, 1);
      responderUltima(terminado({ fin: '2026-11-23T10:01:25Z' }));
      await pasan(MARGEN_PINTADO_MS);

      expect(seleccionado()).toBe(1);
      expect(tarjeta()).toBeNull();
    });

    it('salir de la página con el lanzamiento a medias no lo corta: si la API dice que no, el aviso sale igual', async () => {
      await conAgentes();

      botonClaude()!.click();
      fixture.destroy();
      const peticion = http.expectOne(URL_LANZAR);
      expect(peticion.cancelled).toBe(false);
      peticion.flush(
        { detail: 'Falta tu perfil de búsqueda.' },
        { status: 409, statusText: 'Conflict' },
      );

      expect(avisos.error).toHaveBeenCalledWith('Falta tu perfil de búsqueda.');
    });

    it('si no sale, no toca la lista ni el rastreo abierto, y el botón de arriba manda a «Reintentar»', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(7, rastreo({ estado: 'Error', error: 'Se acabó el tiempo.' }));

      // Ni escaneo ni lista: lo comprueba http.verify
      expect(seleccionado()).toBe(1);
      expect(tarjeta()?.textContent).toContain('No ha salido. Se acabó el tiempo.');
      expect(resumen()).toBeUndefined();
      expect(boton(elemento(), 'Reintentar')).toBeDefined();
      expect(botonClaude()!.textContent).toContain(TEXTO_BOTON);
      expect(desactivado()).toBe(true);
      expect(avisoBoton()).toBe('Usa «Reintentar» en el aviso de abajo.');
      // Desactivado de verdad: no lanza otro (lo comprueba http.verify)
      botonClaude()!.click();
    });

    it('si no sale pero deja un rastreo, lo abre para que se vean sus apartadas, sin llevarse el foco', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(
        7,
        rastreo({ estado: 'Error', error: 'La respuesta de Claude no vale.', rastreoId: 2 }),
      );
      await responderRastreoNuevo();

      expect(elemento().querySelector('app-tarjeta-oferta')?.textContent).toContain('Nueva SA');
      // El foco sigue donde estaba, en la tarjeta que cuenta el error
      expect(tarjeta()!.contains(document.activeElement)).toBe(true);
      expect(tarjeta()?.textContent).toContain('No ha salido. La respuesta de Claude no vale.');
      expect(elemento().textContent).not.toContain(SIN_NOVEDAD);
      expect(desactivado()).toBe(true);
    });

    it('cancelado tampoco toca la selección', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(7, rastreo({ estado: 'Cancelada' }));

      expect(seleccionado()).toBe(1);
      expect(tarjeta()?.textContent).toContain('Cancelada');
    });

    it('tras reintentar sigue la nueva y, si acaba bien, abre su rastreo', async () => {
      await conAgentes();
      await lanzar();
      await seguimiento(7, rastreo({ estado: 'Error', error: 'Se interrumpió.' }));

      boton(elemento(), 'Reintentar').click();
      http.expectOne(`${URL_EJECUCIONES}/7/reintentar`).flush(rastreo({ id: 8 }));
      await pasan(MARGEN_PINTADO_MS);
      expect(botonClaude()!.textContent).toContain('Claude está buscando…');
      expect(avisoBoton()).toBe(AVISO);
      await seguimiento(8, terminado({ id: 8, fin: '2026-11-23T10:01:30Z' }));

      await responderRastreoNuevo();
    });

    it('al entrar retoma el rastreo que sigue en marcha', async () => {
      await conAgentes(rastreo({ estado: 'EnCurso', inicio: '2026-11-23T10:00:00Z' }));

      expect(tarjeta()?.textContent).toContain('Rastreando ofertas…');
      expect(tarjeta()?.textContent).toContain(`(máximo 30${NBSP}min)`);
      expect(botonClaude()!.textContent).toContain('Claude está buscando…');
      expect(desactivado()).toBe(true);
    });

    it('al volver, uno que terminó bien hace poco enseña su tarjeta con el resumen y abre su rastreo; la vez siguiente, ya no', async () => {
      await crear(true);
      vi.useFakeTimers();
      vi.setSystemTime(AHORA);
      const bandeja = TestBed.inject(RastreosService);
      bandeja.seleccionar(1);
      http.expectOne('/api/rastreos/1').flush(crearDetalleRastreo({ id: 1 }));
      // Sigue abierto el que se estaba viendo, aunque el nuevo sea el primero de la lista
      responderBandeja(DOS, 1);
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
      await pasan(0);
      http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
      responderUltima(terminado());
      expect(seleccionado()).toBe(2);
      http.expectOne('/api/rastreos/2').flush(DETALLE_NUEVO);
      await pasan(MARGEN_PINTADO_MS);

      expect(tarjeta()?.textContent).toContain('Hecha');
      expect(resumen()).toBe(RESUMEN);
      expect(elemento().querySelector('app-tarjeta-oferta')?.textContent).toContain('Nueva SA');
      expect(desactivado()).toBe(false);

      // Eduardo elige otro, sale y vuelve: no se le lleva otra vez al de Claude
      bandeja.seleccionar(1);
      http.expectOne('/api/rastreos/1').flush(crearDetalleRastreo({ id: 1 }));
      fixture.destroy();
      fixture = TestBed.createComponent(RastreosPageComponent);
      await pasan(MARGEN_PINTADO_MS);
      responderBandeja(DOS, 1);
      responderUltima(terminado());
      await pasan(MARGEN_PINTADO_MS);

      expect(seleccionado()).toBe(1);
      expect(tarjeta()).toBeNull();
    });

    it('al volver, si su rastreo llega con la lista aún en camino, se abre ese', async () => {
      await crear(true);
      vi.useFakeTimers();
      vi.setSystemTime(AHORA);
      http.expectOne('/api/candidaturas').flush([]);
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
      await pasan(0);
      http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
      responderUltima(terminado());
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      // El primero de la lista es otro más reciente: se abre el de Claude, no ese
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 3, fecha: '2026-11-24' }), ...DOS]);

      expect(seleccionado()).toBe(2);
      http.expectOne('/api/rastreos/2').flush(DETALLE_NUEVO);
      await pasan(MARGEN_PINTADO_MS);
      expect(resumen()).toBe(RESUMEN);
    });

    it('al volver, uno que terminó hace más de 10 min no se enseña ni cambia el rastreo abierto', async () => {
      await conAgentes(terminado({ fin: '2026-11-23T09:51:00Z', rastreoId: 1 }), [
        crearRastreo({ id: 5 }),
        crearRastreo({ id: 1 }),
      ]);

      expect(tarjeta()).toBeNull();
      expect(seleccionado()).toBe(5);
      expect(botonClaude()!.textContent).toContain(TEXTO_BOTON);
    });

    it('al volver, uno que no salió no se enseña', async () => {
      await conAgentes(
        rastreo({ estado: 'Error', fin: '2026-11-23T10:00:00Z', error: 'Se acabó el tiempo.' }),
      );

      expect(tarjeta()).toBeNull();
      expect(desactivado()).toBe(false);
    });

    it('sin rastreos, el botón va dentro del estado vacío, que dice qué pulsar', async () => {
      await conAgentes(null, []);

      const vacio = [...elemento().querySelectorAll('p')].find((p) =>
        p.textContent?.includes('Todavía no hay rastreos.'),
      )!.parentElement!;
      expect(vacio.textContent).toContain(
        'Pulsa «Buscar ofertas nuevas con Claude» y el primero saldrá aquí.',
      );
      expect(vacio.contains(botonClaude()!)).toBe(true);
      expect(avisoBoton()).toBe(AVISO);
      // Uno solo: arriba no se repite
      const iguales = [...elemento().querySelectorAll('button')].filter((b) =>
        b.textContent?.includes(TEXTO_BOTON),
      );
      expect(iguales).toHaveLength(1);
      await lanzar();
      expect(tarjeta()!.contains(document.activeElement)).toBe(true);
      // Ya está buscando: no manda pulsar un botón desactivado
      expect(vacio.textContent).not.toContain('Pulsa');
      expect(vacio.textContent).toContain(
        'Claude está buscando: cuando termine, el primero saldrá aquí.',
      );
      expect(vacio.contains(botonClaude()!)).toBe(true);
    });

    it('sin rastreos, «Actualizar» no saca el botón del estado vacío ni le quita el foco', async () => {
      await conAgentes(null, []);
      const claude = botonClaude()!;
      claude.focus();

      boton(elemento(), 'Actualizar').click();
      await pasan(MARGEN_PINTADO_MS);

      expect(botonClaude()).toBe(claude);
      expect(document.activeElement).toBe(claude);
      expect(elemento().textContent).toContain('Todavía no hay rastreos.');
      http.expectOne('/api/candidaturas').flush([]);
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http.expectOne('/api/rastreos').flush([]);
      await pasan(MARGEN_PINTADO_MS);
      expect(botonClaude()).toBe(claude);
    });

    it('un 409 al lanzar se enseña como aviso y deja volver a probar', async () => {
      await conAgentes();

      botonClaude()!.click();
      http
        .expectOne(URL_LANZAR)
        .flush({ detail: 'Falta tu perfil de búsqueda.' }, { status: 409, statusText: 'Conflict' });
      await pasan(MARGEN_PINTADO_MS);

      expect(avisos.error).toHaveBeenCalledWith('Falta tu perfil de búsqueda.');
      expect(tarjeta()).toBeNull();
      expect(botonClaude()!.textContent).toContain(TEXTO_BOTON);
      expect(desactivado()).toBe(false);
    });

    it('si la tarea se pierde, lo dice y se puede lanzar otra vez', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(7, null);

      expect(tarjeta()?.textContent).toContain('No se encuentra');
      expect(botonClaude()!.textContent).toContain(TEXTO_BOTON);
      expect(desactivado()).toBe(false);
    });
  });
});
