import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import {
  AgentesService,
  INTERVALO_SEGUIMIENTO_MS,
} from '../../../agentes/services/agentes.service';
import { crearEjecucion, crearEstadoAgentes } from '../../../agentes/utils/ejecucion-de-prueba';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import { PropuestasPerfil } from '../../interfaces/propuestas-perfil.interface';
import { PerfilService } from '../../services/perfil.service';
import { crearPerfil } from '../../utils/perfil-de-prueba';
import { crearPropuesta, crearPropuestas } from '../../utils/propuestas-de-prueba';
import { MejorarPerfil } from './mejorar-perfil';

const URL_EJECUCIONES = '/api/agentes/ejecuciones';
const URL_MEJORAR = '/api/agentes/mejorar-perfil';
const URL_PROPUESTAS = '/api/perfil/propuestas';
/** Un temporizador que se programa dentro de otro corre 1 ms después: así llega el pintado */
const MARGEN_PINTADO_MS = 1;

const mejora = (cambios: Partial<EjecucionAgente> = {}) =>
  crearEjecucion({
    id: 7,
    tarea: 'MejorarPerfil',
    candidaturaId: null,
    candidatura: null,
    ...cambios,
  });

const TANDA = crearPropuestas({
  propuestas: [
    crearPropuesta({ id: 1 }),
    crearPropuesta({
      id: 2,
      tipo: 'Anadir',
      linea: 12,
      seccion: 'Experiencia',
      antes: '- Desarrollador en Acme (2022-2025)',
      despues: '- Angular 22 con signals',
      porque: 'Sale en tres de tus candidaturas.',
    }),
    crearPropuesta({ id: 3, tipo: 'Quitar', linea: 6, antes: '- Solo jornada completa' }),
  ],
  descartadas: [
    { linea: 40, motivo: 'Esa línea no existe en el perfil.' },
    { linea: 2, motivo: 'Cambiaría un título.' },
  ],
});

describe('MejorarPerfil', () => {
  let fixture: ComponentFixture<MejorarPerfil>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    localStorage.clear();
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [MejorarPerfil],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    (fixture?.nativeElement as HTMLElement | undefined)?.remove();
    vi.useRealTimers();
    http.verify();
    localStorage.clear();
  });

  async function pasan(ms: number): Promise<void> {
    await vi.advanceTimersByTimeAsync(ms);
  }

  function responderTanda(tanda: PropuestasPerfil | null): void {
    const peticion = http.expectOne(URL_PROPUESTAS);
    if (tanda) {
      peticion.flush(tanda);
    } else {
      peticion.flush({ detail: 'No hay.' }, { status: 404, statusText: 'Not Found' });
    }
  }

  async function crear(): Promise<void> {
    vi.useFakeTimers();
    fixture = TestBed.createComponent(MejorarPerfil);
    document.body.appendChild(fixture.nativeElement);
    await pasan(0);
  }

  /** Al entrar: la última tanda (sin esperar a los agentes), info, estado y la última mejora */
  async function abrir(
    ultima: EjecucionAgente | null = null,
    tanda: PropuestasPerfil | null = null,
  ): Promise<void> {
    await crear();
    responderTanda(tanda);
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
    await pasan(0);
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    const ultimas = http.expectOne((r) => r.url === URL_EJECUCIONES);
    expect(ultimas.request.params.toString()).toBe('tarea=MejorarPerfil&limite=1');
    ultimas.flush(ultima ? [ultima] : []);
    await pasan(MARGEN_PINTADO_MS);
  }

  async function conTanda(tanda = TANDA): Promise<void> {
    await abrir(null, tanda);
  }

  const elemento = () => fixture.nativeElement as HTMLElement;
  const texto = () => elemento().textContent ?? '';
  const boton = (t: string) =>
    [...elemento().querySelectorAll('button')].find((b) => b.textContent?.trim().startsWith(t));
  const casillas = () => [...elemento().querySelectorAll<HTMLInputElement>('input[type=checkbox]')];
  const casilla = (t: string) => casillas().find((c) => c.getAttribute('aria-label')?.includes(t))!;
  const estado = () => elemento().querySelector('[role=status]#mejorar-perfil-estado');
  const alerta = () => elemento().querySelector('#revision-propuestas-error')?.textContent?.trim();

  async function pulsar(control: HTMLElement): Promise<void> {
    control.click();
    await pasan(MARGEN_PINTADO_MS);
  }

  async function conflictoAlGuardar(codigo: string, detail: string): Promise<void> {
    http
      .expectOne(`${URL_PROPUESTAS}/7/aplicar`)
      .flush({ detail, codigo }, { status: 409, statusText: 'Conflict' });
    await pasan(MARGEN_PINTADO_MS);
  }

  it('sin agentes ni propuestas (el móvil, apagados) no enseña nada', async () => {
    await crear();
    responderTanda(null);
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: false }));
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('button')).toBeNull();
    expect(texto()).toBe('');
  });

  it('sin agentes, una tanda pendiente se revisa y se guarda igual (sin ofrecer pedir otras)', async () => {
    await crear();
    responderTanda(TANDA);
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: false }));
    await pasan(MARGEN_PINTADO_MS);

    expect(casillas()).toHaveLength(3);
    expect(boton('Descartar todas')).toBeDefined();
    expect(boton('Pedir otras')).toBeUndefined();
    expect(texto()).not.toContain('tope diario');
  });

  it('el botón de pedir no sale hasta saber si ya hay una en marcha', async () => {
    await crear();
    responderTanda(null);
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
    await pasan(0);
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    await pasan(MARGEN_PINTADO_MS);
    expect(boton('Mejorar el perfil con Claude')).toBeUndefined();

    http.expectOne((r) => r.url === URL_EJECUCIONES).flush([]);
    await pasan(MARGEN_PINTADO_MS);
    expect(boton('Mejorar el perfil con Claude')).toBeDefined();
  });

  it('sin propuestas pendientes ofrece pedirlas: qué hace, que no inventa y el gasto debajo', async () => {
    await abrir();

    const pedir = boton('Mejorar el perfil con Claude')!;
    expect(texto()).toContain('Tú decides cuáles guardar.');
    expect(texto()).toContain('no se inventa experiencia');
    expect(pedir.nextElementSibling?.textContent).toContain(
      'Usa un poco de tu tope diario de Claude.',
    );
    expect(texto()).not.toMatch(/USD|\$/);
    // El anuncio va antes que el botón
    expect(
      estado()!.compareDocumentPosition(pedir) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
  });

  it('al pedir sigue la tarea y, al terminar, anuncia y enseña las propuestas sin marcar', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    const peticion = http.expectOne(URL_MEJORAR);
    expect(peticion.request.body).toEqual({});
    peticion.flush(mejora(), { status: 202, statusText: 'Accepted' });
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('app-estado-ejecucion')).not.toBeNull();
    expect(boton('Mejorar el perfil con Claude')).toBeUndefined();
    expect(elemento().querySelector('app-estado-ejecucion')?.contains(document.activeElement)).toBe(
      true,
    );
    expect(texto()).toContain('Puedes seguir con otra cosa o salir de aquí');

    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/7`).flush(mejora({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    expect(estado()?.textContent?.trim()).toBe('');
    http.expectOne(`${URL_PROPUESTAS}/7`).flush(TANDA);
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('app-estado-ejecucion')).toBeNull();
    expect(estado()?.textContent?.trim()).toBe('Claude ha terminado: propone 3 cambios.');
    expect(document.activeElement?.id).toBe('mejorar-perfil-titulo');
    expect(texto()).toContain('Claude propuso 3 cambios el 4 dic 2026, 11:00.');
    expect(texto()).toContain('Marca los que quieras guardar.');
    expect(casillas().every((c) => !c.checked)).toBe(true);
  });

  it('recién terminada sin nada que mejorar: lo dice y solo ofrece pedir otras', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http.expectOne(URL_MEJORAR).flush(mejora());
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/7`).flush(mejora({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne(`${URL_PROPUESTAS}/7`).flush({ ...TANDA, propuestas: [], descartadas: [] });
    await pasan(MARGEN_PINTADO_MS);

    expect(estado()?.textContent?.trim()).toBe(
      'Claude ha terminado y no ha encontrado nada que mejorar.',
    );
    expect(texto()).toContain('Claude no encontró nada que mejorar.');
    expect(boton('Descartar todas')).toBeUndefined();
    expect(boton('Pedir otras propuestas')).toBeDefined();
  });

  it('si fallan al leerlas, solo la alerta, y se puede volver a intentar sin pedir otras', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http.expectOne(URL_MEJORAR).flush(mejora());
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/7`).flush(mejora({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne(`${URL_PROPUESTAS}/7`).flush(null, { status: 500, statusText: 'Error' });
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('[role=alert]')?.textContent).toContain('código 500');
    expect(estado()?.textContent?.trim()).toBe('');
    await pulsar(boton('Volver a intentarlo')!);
    http.expectOne(`${URL_PROPUESTAS}/7`).flush(TANDA);
    await pasan(MARGEN_PINTADO_MS);
    expect(casillas()).toHaveLength(3);
  });

  it('al guardar lo anuncia con el foco y pide abrir sus secciones', async () => {
    await conTanda();
    const guardadas: string[][] = [];
    fixture.componentInstance.guardadas.subscribe((t) => guardadas.push(t));
    await pulsar(casilla('Quitar'));
    await pulsar(boton('Guardar 1 cambio en el perfil')!);

    const peticion = http.expectOne(`${URL_PROPUESTAS}/7/aplicar`);
    expect(peticion.request.body).toEqual({ hash: 'hash-1', ids: [3] });
    peticion.flush(crearPerfil({ editable: true, hash: 'hash-2' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(TestBed.inject(PerfilService).perfil()?.hash).toBe('hash-2');
    expect(casillas()).toHaveLength(0);
    expect(estado()?.textContent?.trim()).toBe('Guardado 1 cambio en «Filtros de búsqueda».');
    expect(document.activeElement).toBe(estado());
    expect(guardadas).toEqual([['Filtros de búsqueda']]);
    expect(boton('Mejorar el perfil con Claude')).toBeDefined();
  });

  it('guardado sin comprobar: lo anuncia como guardado y lleva el foco al anuncio', async () => {
    await conTanda();
    await pulsar(casilla('Quitar'));
    await pulsar(boton('Guardar 1 cambio en el perfil')!);
    await conflictoAlGuardar('GuardadoSinComprobar', 'No se ha podido volver a leer.');
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true, hash: 'hash-2' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(alerta()).toBeUndefined();
    expect(estado()?.textContent?.trim()).toBe(
      'Se ha guardado en el perfil, pero no se ha podido comprobar.',
    );
    expect(document.activeElement).toBe(estado());
  });

  it('al descartar todas, el foco va a pedir otras', async () => {
    await conTanda();
    await pulsar(boton('Descartar todas')!);

    expect(casillas()).toHaveLength(0);
    expect(document.activeElement?.id).toBe('mejorar-perfil-boton');
  });

  it('si falla el guardado, se quita el anuncio de que Claude ha terminado', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http.expectOne(URL_MEJORAR).flush(mejora());
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/7`).flush(mejora({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne(`${URL_PROPUESTAS}/7`).flush(TANDA);
    await pasan(MARGEN_PINTADO_MS);
    expect(estado()?.textContent?.trim()).toBe('Claude ha terminado: propone 3 cambios.');

    await pulsar(casilla('Cambiar'));
    await pulsar(boton('Guardar 1 cambio')!);
    await conflictoAlGuardar('PerfilOcupado', 'Claude está usando el perfil.');

    expect(estado()?.textContent?.trim()).toBe('');
    expect(texto()).toContain('Claude está usando el perfil.');
  });

  it('si ya hay una en marcha (409), sigue esa por su id', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http
      .expectOne(URL_MEJORAR)
      .flush(
        { detail: 'Ya se está mejorando.', codigo: 'MejoraPerfilEnMarcha', ejecucionId: 9 },
        { status: 409, statusText: 'Conflict' },
      );
    expect(boton('Mejorar el perfil con Claude')?.getAttribute('aria-disabled')).toBe('true');
    http.expectOne(`${URL_EJECUCIONES}/9`).flush(mejora({ id: 9, estado: 'EnCurso' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('app-estado-ejecucion')).not.toBeNull();
    expect(texto()).not.toContain('Ya se está mejorando.');
  });

  it('si la del 409 ya ha terminado bien, enseña sus propuestas', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http
      .expectOne(URL_MEJORAR)
      .flush(
        { detail: 'Ya se está mejorando.', codigo: 'MejoraPerfilEnMarcha', ejecucionId: 9 },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne(`${URL_EJECUCIONES}/9`).flush(mejora({ id: 9, estado: 'Ok' }));
    http.expectOne(`${URL_PROPUESTAS}/9`).flush({ ...TANDA, ejecucionId: 9 });
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('app-estado-ejecucion')).toBeNull();
    expect(casillas()).toHaveLength(3);
    expect(estado()?.textContent?.trim()).toBe('Claude ha terminado: propone 3 cambios.');
  });

  it('si no se puede leer la del 409, dice lo que contestó la API y deja el botón', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http
      .expectOne(URL_MEJORAR)
      .flush(
        { detail: 'Ya se está mejorando.', codigo: 'MejoraPerfilEnMarcha', ejecucionId: 9 },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne(`${URL_EJECUCIONES}/9`).flush(null, { status: 500, statusText: 'Error' });
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('[role=alert]')?.textContent).toContain(
      'Ya se está mejorando.',
    );
    expect(elemento().querySelector('app-estado-ejecucion')).toBeNull();
    expect(boton('Mejorar el perfil con Claude')?.getAttribute('aria-disabled')).toBeNull();
  });

  it('la tarjeta de la tarea sigue aunque ya no se puedan lanzar más (otra copia lleva la cola)', async () => {
    await abrir(mejora({ estado: 'EnCurso' }));
    TestBed.inject(AgentesService).cargarEstado();
    http
      .expectOne('/api/agentes/estado')
      .flush(crearEstadoAgentes({ llevaLaCola: false, motivoCola: 'Otra copia lleva la cola.' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('app-estado-ejecucion')).not.toBeNull();
    expect(boton('Mejorar el perfil con Claude')).toBeUndefined();
  });

  it('otro 409 (sin perfil, tope de hoy) se enseña con su texto y deja el botón', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http
      .expectOne(URL_MEJORAR)
      .flush(
        { detail: 'Ya has llegado al tope de uso de Claude de hoy.' },
        { status: 409, statusText: 'Conflict' },
      );
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('[role=alert]')?.textContent).toContain('tope de uso');
    expect(boton('Mejorar el perfil con Claude')).toBeDefined();
  });

  it('al entrar retoma la que sigue en marcha y deja de enseñar la tanda anterior', async () => {
    await abrir(mejora({ estado: 'EnCurso' }), TANDA);

    expect(elemento().querySelector('app-estado-ejecucion')).not.toBeNull();
    expect(casillas()).toHaveLength(0);
    expect(boton('Mejorar el perfil con Claude')).toBeUndefined();
  });

  it('si termina mal, la tarjeta se queda (con «Reintentar») y no hay otro botón', async () => {
    await abrir();
    await pulsar(boton('Mejorar el perfil con Claude')!);
    http.expectOne(URL_MEJORAR).flush(mejora());
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http
      .expectOne(`${URL_EJECUCIONES}/7`)
      .flush(mejora({ estado: 'Error', error: 'Claude no ha contestado a tiempo.' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(texto()).toContain('Claude no ha contestado a tiempo.');
    expect(boton('Reintentar')).toBeDefined();
    expect(boton('Mejorar el perfil con Claude')).toBeUndefined();
  });

  it('una tanda que ya no se puede guardar dice por qué y ofrece pedir otras', async () => {
    await conTanda({
      ...TANDA,
      aplicables: false,
      motivoNoAplicables: 'Las propuestas no se pueden leer.',
    });

    expect(texto()).toContain('Las propuestas no se pueden leer.');
    expect(casillas()).toHaveLength(0);
    expect(boton('Pedir otras propuestas')).toBeDefined();
  });
});
