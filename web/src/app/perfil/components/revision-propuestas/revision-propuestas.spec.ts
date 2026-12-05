import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ModoEjecucion } from '../../../core/interfaces/sistema-info.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import { PropuestasPerfil } from '../../interfaces/propuestas-perfil.interface';
import { PerfilService } from '../../services/perfil.service';
import { PropuestasPerfilService } from '../../services/propuestas-perfil.service';
import { crearPerfil } from '../../utils/perfil-de-prueba';
import { crearPropuesta, crearPropuestas } from '../../utils/propuestas-de-prueba';
import { PropuestasGuardadas, RevisionPropuestas } from './revision-propuestas';

const URL_PROPUESTAS = '/api/perfil/propuestas';
const URL_APLICAR = `${URL_PROPUESTAS}/7/aplicar`;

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

describe('RevisionPropuestas', () => {
  let fixture: ComponentFixture<RevisionPropuestas>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let guardadas: PropuestasGuardadas[];
  let fallos: number;
  let descartes: number;

  async function abrir(
    tanda: PropuestasPerfil = TANDA,
    modo: ModoEjecucion = 'Local',
  ): Promise<void> {
    localStorage.clear();
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [RevisionPropuestas],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    if (modo === 'Demo') {
      TestBed.inject(SistemaService).cargarInfo();
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ modo }));
    }
    fixture = TestBed.createComponent(RevisionPropuestas);
    document.body.appendChild(fixture.nativeElement);
    guardadas = [];
    fallos = 0;
    descartes = 0;
    fixture.componentInstance.guardadas.subscribe((g) => guardadas.push(g));
    fixture.componentInstance.fallo.subscribe(() => fallos++);
    fixture.componentInstance.descartadas.subscribe(() => descartes++);
    TestBed.inject(PropuestasPerfilService).cargar(7);
    http.expectOne(`${URL_PROPUESTAS}/7`).flush(tanda);
    await fixture.whenStable();
  }

  afterEach(() => {
    (fixture?.nativeElement as HTMLElement | undefined)?.remove();
    http.verify();
    localStorage.clear();
  });

  const elemento = () => fixture.nativeElement as HTMLElement;
  const texto = () => elemento().textContent ?? '';
  const boton = (t: string) =>
    [...elemento().querySelectorAll('button')].find((b) => b.textContent?.trim().startsWith(t));
  const casillas = () => [...elemento().querySelectorAll<HTMLInputElement>('input[type=checkbox]')];
  const casilla = (t: string) => casillas().find((c) => c.getAttribute('aria-label')?.includes(t))!;
  const error = () => elemento().querySelector('#revision-propuestas-error')?.textContent?.trim();
  const tarjetas = () => [...elemento().querySelectorAll('app-propuesta-perfil')];

  async function pulsar(control: HTMLElement): Promise<void> {
    control.click();
    await fixture.whenStable();
  }

  async function guardarConflicto(codigo: string, detail: string): Promise<void> {
    await pulsar(casilla('Cambiar'));
    await pulsar(boton('Guardar 1 cambio')!);
    http.expectOne(URL_APLICAR).flush({ detail, codigo }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
  }

  it('en la demo se leen todas, sin casillas ni guardar ni descartar', async () => {
    await abrir(
      {
        ...TANDA,
        aplicables: false,
        motivoNoAplicables: 'En la demo el perfil solo se puede leer.',
      },
      'Demo',
    );

    expect(texto()).toContain('Claude propuso 3 cambios el 4 dic 2026, 11:00.');
    expect(texto()).toContain('En la demo el perfil solo se puede leer.');
    expect(tarjetas().length).toBe(3);
    expect(casillas()).toEqual([]);
    expect(elemento().querySelectorAll('button').length).toBe(0);
  });

  it('agrupa por sección con lo de ahora y lo que quedaría; las casillas nombran sección y texto', async () => {
    await abrir();

    expect(texto()).toContain('Claude propuso 3 cambios el 4 dic 2026, 11:00.');
    expect(texto()).toContain('Marca los que quieras guardar.');
    const leyendas = [...elemento().querySelectorAll('legend')].map((l) => l.textContent?.trim());
    expect(leyendas).toEqual(['Filtros de búsqueda', 'Experiencia']);
    const [cambio, quitar, nueva] = tarjetas();
    expect(cambio.textContent).toContain('Cambio');
    expect(cambio.textContent).not.toContain('línea 4');
    expect(cambio.querySelector('del')?.previousElementSibling?.textContent).toBe('Ahora: ');
    expect(cambio.querySelector('ins')?.previousElementSibling?.textContent).toBe('Quedaría: ');
    expect(quitar.textContent).toContain('Quitar línea');
    expect(quitar.textContent).toContain('Se quita:');
    expect(quitar.querySelector('ins')).toBeNull();
    expect(nueva.textContent).toContain('Línea nueva');
    expect(nueva.textContent).toContain('Se añade:');
    expect(nueva.textContent).toContain('Detrás de «- Desarrollador en Acme (2022-2025)»');
    expect(nueva.querySelector('mat-checkbox')?.textContent?.trim()).toBe('Aceptar');
    expect(casillas().every((c) => !c.checked)).toBe(true);
    expect(casilla('Añadir').getAttribute('aria-label')).toBe(
      'Aceptar: Añadir en «Experiencia» detrás de «- Desarrollador en Acme (2022-2025)»: «- Angular 22 con signals»',
    );
    expect(casilla('Añadir').getAttribute('aria-describedby')).toBe('propuesta-perfil-2-porque');
  });

  it('las líneas en blanco se dicen, no se tachan en vacío', async () => {
    await abrir({
      ...TANDA,
      propuestas: [
        crearPropuesta({ id: 4, tipo: 'Anadir', antes: '', despues: '- Go' }),
        crearPropuesta({ id: 5, tipo: 'Quitar', linea: 8, antes: '  ', despues: '' }),
      ],
    });

    expect(texto()).toContain('Detrás de una línea en blanco');
    expect(elemento().querySelector('del')).toBeNull();
    expect(texto()).toContain('(línea en blanco)');
  });

  it('un toque en la tarjeta la marca y se nota en la tarjeta', async () => {
    await abrir();
    const [cambio] = tarjetas();
    await pulsar(cambio.querySelector<HTMLElement>('p')!);

    expect(casilla('Cambiar').checked).toBe(true);
    expect(cambio.firstElementChild?.className).toContain('border-primary');
    await pulsar(cambio.querySelector<HTMLElement>('p')!);
    expect(casilla('Cambiar').checked).toBe(false);
  });

  it('las que la app no deja usar van plegadas, solo con su motivo', async () => {
    await abrir();

    const plegada = [...elemento().querySelectorAll('details')].at(-1)!;
    expect(plegada.open).toBe(false);
    expect(plegada.querySelector('summary')?.textContent).toContain(
      'Claude propuso 2 cambios más que no se pueden guardar',
    );
    const motivos = [...plegada.querySelectorAll('li')].map((l) => l.textContent?.trim());
    expect(motivos).toEqual(['Esa línea no existe en el perfil.', 'Cambiaría un título.']);
  });

  it('sin nada marcado no deja guardar y dice por qué', async () => {
    await abrir();
    const guardar = boton('Guardar en el perfil')!;

    expect(guardar.getAttribute('aria-disabled')).toBe('true');
    expect(guardar.getAttribute('aria-describedby')).toBe('revision-propuestas-pista');
    expect(texto()).toContain('Marca al menos un cambio para guardarlo.');
    await pulsar(guardar);
    http.expectNone(URL_APLICAR);
  });

  it('con una sección abierta en el editor no deja guardar y dice cuál', async () => {
    await abrir();
    fixture.componentRef.setInput('seccionEnEdicion', 'Experiencia');
    await pulsar(casilla('Quitar'));
    const guardar = boton('Guardar 1 cambio en el perfil')!;

    expect(guardar.getAttribute('aria-disabled')).toBe('true');
    expect(elemento().querySelector('#revision-propuestas-pista')?.textContent?.trim()).toBe(
      'Antes guarda o cancela «Experiencia».',
    );
    await pulsar(guardar);
    http.expectNone(URL_APLICAR);
  });

  it('con una sección sin título en el editor tampoco deja guardar, sin nombrarla', async () => {
    await abrir();
    fixture.componentRef.setInput('seccionEnEdicion', '');
    await pulsar(casilla('Quitar'));

    expect(boton('Guardar 1 cambio en el perfil')!.getAttribute('aria-disabled')).toBe('true');
    expect(elemento().querySelector('#revision-propuestas-pista')?.textContent?.trim()).toBe(
      'Antes guarda o cancela la sección que estás editando.',
    );
  });

  it('guarda solo las marcadas, pone el perfil nuevo y dice qué secciones ha cambiado', async () => {
    await abrir();
    await pulsar(casilla('Quitar'));
    await pulsar(boton('Guardar 1 cambio en el perfil')!);

    const peticion = http.expectOne(URL_APLICAR);
    expect(peticion.request.body).toEqual({ hash: 'hash-1', ids: [3] });
    peticion.flush(crearPerfil({ editable: true, hash: 'hash-2' }));
    await fixture.whenStable();

    expect(TestBed.inject(PerfilService).perfil()?.hash).toBe('hash-2');
    expect(casillas()).toHaveLength(0);
    expect(guardadas).toEqual([
      {
        secciones: ['Filtros de búsqueda'],
        anuncio: 'Guardado 1 cambio en «Filtros de búsqueda».',
      },
    ]);
  });

  it('todas marcadas: manda todas y nombra cada sección', async () => {
    await abrir();
    for (const c of casillas()) {
      await pulsar(c);
    }
    await pulsar(boton('Guardar 3 cambios en el perfil')!);

    const peticion = http.expectOne(URL_APLICAR);
    expect(peticion.request.body.ids).toEqual([1, 2, 3]);
    peticion.flush(crearPerfil({ editable: true }));
    await fixture.whenStable();
    expect(guardadas[0].anuncio).toBe(
      'Guardados 3 cambios en «Filtros de búsqueda» y «Experiencia».',
    );
  });

  it('guardado sin comprobar cuenta como guardado, con su aviso', async () => {
    await abrir();
    await guardarConflicto('GuardadoSinComprobar', 'No se ha podido volver a leer.');
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true, hash: 'hash-2' }));
    await fixture.whenStable();

    expect(error()).toBeUndefined();
    expect(fallos).toBe(0);
    expect(guardadas[0].anuncio).toBe(
      'Se ha guardado en el perfil, pero no se ha podido comprobar.',
    );
  });

  it('un 400 deja su mensaje con el foco (sin role="alert"), y marcar otra cosa lo quita', async () => {
    await abrir();
    await pulsar(casilla('Añadir'));
    await pulsar(boton('Guardar 1 cambio en el perfil')!);
    http
      .expectOne(URL_APLICAR)
      .flush(
        { errors: { ids: ['En «Experiencia», la línea 12 dejaría el perfil sin guardar.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();

    expect(error()).toBe('En «Experiencia», la línea 12 dejaría el perfil sin guardar.');
    expect(elemento().querySelector('#revision-propuestas-error')?.getAttribute('role')).toBeNull();
    expect(document.activeElement?.id).toBe('revision-propuestas-error');
    expect(fallos).toBe(1);
    expect(casilla('Añadir').checked).toBe(true);

    await pulsar(casilla('Añadir'));
    expect(error()).toBeUndefined();
  });

  it('las que chocan se marcan en su tarjeta (no solo con color), con el foco en la primera y a la vista', async () => {
    await abrir();
    // jsdom no implementa scrollIntoView
    const desplazar = vi.fn();
    tarjetas().forEach((t) => ((t as HTMLElement).scrollIntoView = desplazar));
    await pulsar(casilla('Cambiar'));
    await pulsar(casilla('Añadir'));
    await pulsar(casilla('Quitar'));
    await pulsar(boton('Guardar 3 cambios')!);
    http.expectOne(URL_APLICAR).flush(
      {
        detail: 'No caben juntas.',
        errors: { ids: ['No caben juntas.'] },
        propuestasEnConflicto: [2, 3],
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    // En pantalla, «Quitar» (3) va antes que «Añadir» (2): el foco, a la primera que se ve
    const [cambio, quitar, nueva] = tarjetas();
    expect(error()).toBe('No caben juntas.');
    expect(document.activeElement).toBe(casilla('Quitar'));
    expect(desplazar).toHaveBeenCalledOnce();
    expect(desplazar.mock.contexts[0]).toBe(quitar);
    expect(desplazar).toHaveBeenCalledWith({ block: 'nearest' });
    for (const tarjeta of [quitar, nueva]) {
      expect(tarjeta.textContent).toContain(
        'No se puede guardar junto con las otras que tienen este aviso.',
      );
      expect(tarjeta.firstElementChild?.className).toContain('border-error');
    }
    expect(cambio.textContent).not.toContain('este aviso');
    expect(cambio.firstElementChild?.className).not.toContain('border-error');
    expect(casilla('Añadir').getAttribute('aria-describedby')).toBe(
      'propuesta-perfil-2-conflicto revision-propuestas-error propuesta-perfil-2-porque',
    );
    expect(casilla('Cambiar').getAttribute('aria-describedby')).toBe('propuesta-perfil-1-porque');

    await pulsar(casilla('Cambiar'));
    expect(texto()).not.toContain('este aviso');
    expect(elemento().querySelector('.border-error')).toBeNull();
    expect(casilla('Añadir').getAttribute('aria-describedby')).toBe('propuesta-perfil-2-porque');
  });

  it('si solo una no cabe, no dice que choque con otra', async () => {
    await abrir();
    await pulsar(casilla('Añadir'));
    await pulsar(boton('Guardar 1 cambio')!);
    http
      .expectOne(URL_APLICAR)
      .flush(
        { detail: 'Demasiado largo.', propuestasEnConflicto: [2] },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();

    expect(tarjetas()[2].textContent).toContain(
      'Esta no se puede guardar. Desmárcala para guardar el resto.',
    );
    expect(texto()).not.toContain('choca');
    expect(texto()).not.toContain('junto con las otras');
    expect(document.activeElement).toBe(casilla('Añadir'));
  });

  it('perfil cambiado: tras volver a leer, el motivo una sola vez y con el foco', async () => {
    const motivo =
      'El perfil ha cambiado desde que Claude lo leyó, así que estas propuestas ya no sirven. Pide otras.';
    await abrir();
    await guardarConflicto('PerfilCambiado', motivo);
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true, hash: 'hash-3' }));
    http.expectOne(`${URL_PROPUESTAS}/7`).flush({
      ...TANDA,
      perfilCambiado: true,
      aplicables: false,
      motivoNoAplicables: motivo,
    });
    await fixture.whenStable();

    expect(texto().split(motivo)).toHaveLength(2);
    expect(texto()).not.toContain('Puedes pedir otras.');
    expect(casillas()).toHaveLength(0);
    expect(boton('Guardar')).toBeUndefined();
    expect(document.activeElement?.id).toBe('revision-propuestas-motivo');
  });

  it('ya guardadas: la lista se va y el mensaje queda con el foco', async () => {
    await abrir();
    await guardarConflicto('PropuestasYaAplicadas', 'Estas propuestas ya se han guardado.');
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true, hash: 'hash-2' }));
    http
      .expectOne(`${URL_PROPUESTAS}/7`)
      .flush({ ...TANDA, aplicadas: [1], fechaAplicadas: '2026-12-04T11:00:00Z' });
    await fixture.whenStable();

    expect(casillas()).toHaveLength(0);
    expect(error()).toBe('Estas propuestas ya se han guardado.');
    expect(document.activeElement?.id).toBe('revision-propuestas-error');
  });

  it('descartar todas las quita, avisa con «Deshacer» y deshacer las repone marcadas', async () => {
    await abrir();
    await pulsar(casilla('Cambiar'));
    await pulsar(boton('Descartar todas')!);

    expect(casillas()).toHaveLength(0);
    expect(descartes).toBe(1);
    expect(avisos.exito).toHaveBeenCalledWith('Propuestas descartadas.', {
      texto: 'Deshacer',
      alPulsar: expect.any(Function),
    });

    avisos.exito.mock.calls[0][1].alPulsar();
    await fixture.whenStable();
    expect(casilla('Cambiar').checked).toBe(true);
    expect(document.activeElement?.id).toBe('revision-propuestas-inicio');
  });

  it('sin nada que mejorar no ofrece descartar ni guardar', async () => {
    await abrir({ ...TANDA, propuestas: [], descartadas: [] });

    expect(texto()).toContain('Claude no encontró nada que mejorar.');
    expect(elemento().querySelector('button')).toBeNull();
  });

  it('una tanda que ya no se puede guardar dice por qué, sin casillas', async () => {
    await abrir({ ...TANDA, aplicables: false, motivoNoAplicables: null });

    expect(texto()).toContain('Estos cambios ya no se pueden guardar. Puedes pedir otras.');
    expect(casillas()).toHaveLength(0);
    expect(boton('Descartar todas')).toBeDefined();
  });

  it('salir de la página mientras guarda y que falle no da error ni avisa a nadie', async () => {
    await abrir();
    await pulsar(casilla('Quitar'));
    await pulsar(boton('Guardar 1 cambio')!);
    fixture.destroy();

    http
      .expectOne(URL_APLICAR)
      .flush(
        { detail: 'Ocupado.', codigo: 'PerfilOcupado' },
        { status: 409, statusText: 'Conflict' },
      );
    expect(fallos).toBe(0);
    expect(TestBed.inject(PropuestasPerfilService).errorGuardar()).toBe('Ocupado.');
  });

  it('salir de la página mientras guarda no da error al terminar', async () => {
    await abrir();
    await pulsar(casilla('Quitar'));
    await pulsar(boton('Guardar 1 cambio')!);
    fixture.destroy();

    http.expectOne(URL_APLICAR).flush(crearPerfil({ editable: true }));
    expect(TestBed.inject(PerfilService).perfil()).not.toBeNull();
    expect(guardadas).toEqual([]);
  });
});
