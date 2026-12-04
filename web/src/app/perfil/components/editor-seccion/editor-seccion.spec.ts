import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of, Subject } from 'rxjs';
import { AvisosService } from '../../../shared/services/avisos.service';
import { PerfilService } from '../../services/perfil.service';
import { crearPerfil } from '../../utils/perfil-de-prueba';
import { EditorSeccion } from './editor-seccion';

describe('EditorSeccion', () => {
  let fixture: ComponentFixture<EditorSeccion>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let cerrado: number;

  const SECCION = { titulo: 'Filtros de búsqueda', markdown: '- Remoto' };
  const SECCION_OTRA = { titulo: 'Experiencia', markdown: '- Acme' };

  beforeEach(async () => {
    avisos = { exito: vi.fn(), error: vi.fn() };
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(false) }));
    TestBed.configureTestingModule({
      imports: [EditorSeccion],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AvisosService, useValue: avisos },
        { provide: MatDialog, useValue: { open: abrirDialogo } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(EditorSeccion);
    fixture.componentRef.setInput('indice', 1);
    fixture.componentRef.setInput('seccion', SECCION);
    fixture.componentRef.setInput('hash', 'hash-1');
    cerrado = 0;
    fixture.componentInstance.cerrar.subscribe(() => cerrado++);
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    await fixture.whenStable();
  });

  afterEach(() => {
    http.verify();
    (fixture.nativeElement as HTMLElement).remove();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function cuadro(): HTMLTextAreaElement {
    return elemento().querySelector('textarea')!;
  }

  async function escribir(texto: string): Promise<void> {
    cuadro().value = texto;
    cuadro().dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function pulsar(texto: string): Promise<void> {
    [...elemento().querySelectorAll('button')]
      .find((b) => b.textContent?.trim() === texto)!
      .click();
    await fixture.whenStable();
  }

  function guardado(): ReturnType<HttpTestingController['expectOne']> {
    return http.expectOne((r) => r.method === 'PUT' && r.url === '/api/perfil/secciones/1');
  }

  function servicio(): PerfilService {
    return TestBed.inject(PerfilService);
  }

  function botonGuardar(): HTMLButtonElement {
    return elemento().querySelector<HTMLButtonElement>('button[type="submit"]')!;
  }

  /** Otro editor en el mismo sitio (como al volver a abrir la sección) */
  async function crear(seccion: typeof SECCION | null): Promise<void> {
    (fixture.nativeElement as HTMLElement).remove();
    fixture = TestBed.createComponent(EditorSeccion);
    fixture.componentRef.setInput('indice', 1);
    fixture.componentRef.setInput('seccion', seccion);
    fixture.componentRef.setInput('hash', 'hash-1');
    fixture.componentInstance.cerrar.subscribe(() => cerrado++);
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    await fixture.whenStable();
  }

  async function conflicto(codigo: string, detail: string): Promise<void> {
    guardado().flush({ detail, codigo }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
  }

  it('empieza con el cuerpo de la sección, el foco en el cuadro, el contador y la vista previa', () => {
    expect(cuadro().value).toBe('- Remoto');
    expect(document.activeElement).toBe(cuadro());
    expect(elemento().querySelector('mat-label')?.textContent).toContain(
      'Texto de «Filtros de búsqueda»',
    );
    expect(elemento().textContent).toContain('8 de 20.000');
    expect(elemento().querySelector('[role="region"] li')?.textContent).toBe('Remoto');
  });

  it('la vista previa y el contador siguen a lo que se escribe', async () => {
    await escribir('### Zona\n' + 'a'.repeat(1200));

    expect(elemento().querySelector('[role="region"] h3')?.textContent).toBe('Zona');
    expect(elemento().textContent).toContain('1.209 de 20.000');

    await escribir('');
    expect(elemento().querySelector('[role="region"]')?.textContent).toContain(
      'La sección quedará vacía.',
    );
  });

  it('un título «##» se marca al escribir, sugiere «###» y no se manda', async () => {
    await escribir('- Remoto\n  ## Otra');

    expect(elemento().querySelector('mat-error')?.textContent).toContain(
      'La línea 2 («## Otra») empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.',
    );
    await pulsar('Guardar');
    http.expectNone('/api/perfil/secciones/1');
    expect(document.activeElement).toBe(cuadro());
  });

  it('sin cambios, Guardar y Cancelar cierran sin mandar ni preguntar', async () => {
    await pulsar('Guardar');
    await pulsar('Cancelar');

    expect(cerrado).toBe(2);
    expect(abrirDialogo).not.toHaveBeenCalled();
  });

  it('guarda con el hash, el título y el texto, avisa y cierra', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');

    const peticion = guardado();
    expect(peticion.request.body).toEqual({
      hash: 'hash-1',
      titulo: 'Filtros de búsqueda',
      markdown: '- Híbrido',
    });
    expect(botonGuardar().textContent?.trim()).toBe('Guardando…');
    // Mientras guarda también cuenta: si falla, lo escrito se perdería
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(true);
    peticion.flush(crearPerfil({ hash: 'hash-2' }));
    await fixture.whenStable();

    expect(avisos.exito).toHaveBeenCalledWith('Sección guardada.');
    expect(cerrado).toBe(1);
  });

  it('con aviso en la respuesta no dice «guardada» (lo explica la página)', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    guardado().flush(crearPerfil({ aviso: 'Otro programa lo ha cambiado justo después.' }));
    await fixture.whenStable();

    expect(avisos.exito).not.toHaveBeenCalled();
    expect(cerrado).toBe(1);
  });

  it('con Claude trabajando conserva lo escrito, lo dice y deja volver a probar', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    await conflicto(
      'PerfilOcupado',
      'El equipo /empleo está usando tu perfil ahora mismo. Espera a que termine (suele tardar unos minutos) y pulsa «Guardar» otra vez. No cierres esta página o perderás lo escrito.',
    );

    const alerta = elemento().querySelector<HTMLElement>('[data-error-guardar]')!;
    expect(alerta.getAttribute('role')).toBe('alert');
    expect(alerta.textContent).toContain('El equipo /empleo está usando tu perfil ahora mismo.');
    expect(document.activeElement).toBe(alerta);
    expect(cuadro().value).toBe('- Híbrido');
    expect(cerrado).toBe(0);

    await pulsar('Guardar');
    guardado().flush(crearPerfil());
    await fixture.whenStable();
    expect(cerrado).toBe(1);
  });

  it('si no se puede guardar, enseña el motivo y conserva lo escrito', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    await conflicto('PerfilNoGuardable', 'El archivo es de solo lectura.');

    expect(elemento().querySelector('[data-error-guardar]')?.textContent).toContain(
      'El archivo es de solo lectura.',
    );
    expect(cuadro().value).toBe('- Híbrido');
    expect(cerrado).toBe(0);
  });

  it('si el perfil ha cambiado, lo dice, lo vuelve a leer y conserva lo escrito', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    await conflicto(
      'PerfilCambiado',
      'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
    );

    expect(elemento().querySelector('[data-error-guardar]')?.textContent).toContain(
      'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
    );
    // Mientras lo vuelve a leer, guardar llevaría el hash viejo
    expect(elemento().querySelector('button[type="submit"]')?.getAttribute('aria-disabled')).toBe(
      'true',
    );
    http.expectOne('/api/perfil').flush(crearPerfil({ hash: 'hash-2' }));
    expect(cuadro().value).toBe('- Híbrido');
    expect(cerrado).toBe(0);
  });

  it('si se guardó sin poder comprobarlo, cierra (la página enseña el mensaje)', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    await conflicto('GuardadoSinComprobar', 'Se ha guardado, pero no lo puedo volver a leer.');

    expect(cerrado).toBe(1);
    http.expectOne('/api/perfil').flush(crearPerfil());
  });

  it('un 400 del texto sale junto al cuadro; uno de otro campo, en el aviso', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    guardado().flush(
      { detail: 'Mal.', errors: { markdown: ['La línea 1 lleva algo raro.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(elemento().querySelector('mat-error')?.textContent).toContain(
      'La línea 1 lleva algo raro.',
    );
    expect(elemento().querySelector('[data-error-guardar]')).toBeNull();
    expect(document.activeElement).toBe(cuadro());

    await escribir('- Híbrido en Madrid');
    await pulsar('Guardar');
    guardado().flush(
      { detail: 'Mal.', errors: { titulo: ['El título no es el de esa sección del perfil.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(elemento().querySelector('[data-error-guardar]')?.textContent).toContain(
      'El título no es el de esa sección del perfil.',
    );
  });

  it('con cambios, Cancelar y Esc preguntan y solo cierran si se confirma', async () => {
    await escribir('- Híbrido');
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(true);

    await pulsar('Cancelar');
    expect(abrirDialogo).toHaveBeenCalledTimes(1);
    expect(abrirDialogo.mock.lastCall![1].data).toEqual({
      titulo: '¿Descartar los cambios?',
      mensaje: 'Lo que has cambiado en «Filtros de búsqueda» se perderá.',
      confirmar: 'Descartar cambios',
      cancelar: 'Seguir editando',
    });
    expect(cerrado).toBe(0);

    abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
    cuadro().dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await fixture.whenStable();
    expect(abrirDialogo).toHaveBeenCalledTimes(2);
    expect(cerrado).toBe(1);
  });

  it('si al volver a leer la sección ha cambiado fuera, lo avisa; si ya es otra, no deja guardar', async () => {
    await escribir('- Híbrido');

    fixture.componentRef.setInput('seccion', { ...SECCION, markdown: '- Presencial' });
    await fixture.whenStable();
    expect(elemento().querySelector('[role="status"]')?.textContent).toContain(
      'Esta sección ha cambiado fuera de la app mientras la editabas.',
    );

    fixture.componentRef.setInput('seccion', { titulo: 'Experiencia', markdown: '- Acme' });
    await fixture.whenStable();
    expect(elemento().querySelector('div[role="alert"]')?.textContent).toContain(
      'esta sección ya no está en el mismo sitio, así que no se puede guardar aquí.',
    );
    // La etiqueta sigue diciendo qué sección se estaba editando
    expect(elemento().querySelector('mat-label')?.textContent).toContain('Filtros de búsqueda');
    await pulsar('Guardar');
    http.expectNone('/api/perfil/secciones/1');
    expect(cuadro().value).toBe('- Híbrido');
  });

  it('si se destruye mientras guarda, el guardado sigue; si falla, lo avisa y guarda el borrador', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');

    fixture.destroy();
    // La página lo descarta al salir aceptando perderlo
    servicio().descartarBorrador();
    const peticion = guardado();
    expect(peticion.cancelled).toBe(false);
    peticion.flush(
      {
        detail:
          'El equipo /empleo está usando tu perfil ahora mismo. Espera a que termine (suele tardar unos minutos) y pulsa «Guardar» otra vez. No cierres esta página o perderás lo escrito.',
        codigo: 'PerfilOcupado',
      },
      {
        status: 409,
        statusText: 'Conflict',
      },
    );

    expect(avisos.error).toHaveBeenCalledWith(
      'No se ha guardado el cambio en «Filtros de búsqueda». Al volver a editar esa sección recuperarás lo que escribiste.',
    );
    expect(servicio().borrador()).toEqual(
      expect.objectContaining({
        indice: 1,
        titulo: 'Filtros de búsqueda',
        original: '- Remoto',
        markdown: '- Híbrido',
      }),
    );
  });

  it('si se destruye mientras guarda y se guarda bien, no queda borrador', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');

    fixture.destroy();
    guardado().flush(crearPerfil());

    expect(servicio().borrador()).toBeNull();
    expect(avisos.exito).toHaveBeenCalledWith('Sección guardada.');
  });

  it('lo escrito va al borrador; al abrir otra vez la sección se recupera', async () => {
    servicio().cargar();
    http.expectOne('/api/perfil').flush(crearPerfil({ secciones: [SECCION_OTRA, SECCION] }));
    await escribir('- Híbrido');
    expect(servicio().borrador()?.markdown).toBe('- Híbrido');

    fixture.destroy();
    await crear(SECCION);

    expect(cuadro().value).toBe('- Híbrido');
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(true);
  });

  it('el borrador con cambios de otra sección no se usa ni se pisa al abrir esta', async () => {
    const ajeno = { editor: 999, indice: 0, titulo: 'Otra', original: 'a', markdown: 'b' };
    servicio().guardarBorrador(ajeno);
    fixture.destroy();
    await crear(SECCION);
    expect(cuadro().value).toBe('- Remoto');
    expect(servicio().borrador()).toEqual(ajeno);

    // Al cerrar sin cambios, tampoco lo descarta: no es suyo
    await pulsar('Cancelar');
    fixture.destroy();
    expect(servicio().borrador()).toEqual(ajeno);
  });

  it('sin cambios, su propio borrador se descarta al destruirse; el de otro editor, no', async () => {
    expect(servicio().borrador()?.markdown).toBe('- Remoto');
    fixture.destroy();
    expect(servicio().borrador()).toBeNull();

    await crear(SECCION);
    const otro = {
      editor: 999,
      indice: 1,
      titulo: SECCION.titulo,
      original: '- Remoto',
      markdown: '- Remoto',
    };
    servicio().guardarBorrador(otro);
    fixture.destroy();
    expect(servicio().borrador()).toEqual(otro);
  });

  describe('con dos secciones del mismo título', () => {
    const REPETIDAS = [
      { titulo: SECCION.titulo, markdown: '- Uno' },
      { titulo: SECCION.titulo, markdown: '- Remoto' },
    ];

    async function conBorrador(
      original: string,
      indice: number,
      secciones = REPETIDAS,
    ): Promise<void> {
      servicio().cargar();
      http.expectOne('/api/perfil').flush(crearPerfil({ secciones }));
      fixture.destroy();
      servicio().guardarBorrador({
        editor: 999,
        indice,
        titulo: SECCION.titulo,
        original,
        markdown: '- Escrito',
      });
      await crear(SECCION);
    }

    it('recupera el borrador si esta es la única con su texto de antes', async () => {
      await conBorrador('- Remoto', 0);
      expect(cuadro().value).toBe('- Escrito');
    });

    it('entre secciones idénticas, recupera el borrador solo en la de su posición', async () => {
      const iguales = [SECCION, SECCION];
      await conBorrador('- Remoto', 1, iguales);
      expect(cuadro().value).toBe('- Escrito');

      await conBorrador('- Remoto', 0, iguales);
      expect(cuadro().value).toBe('- Remoto');
    });

    it('con varias candidatas no basta la posición: si su texto de antes no está, no lo recupera', async () => {
      await conBorrador('- Otro', 1);
      expect(cuadro().value).toBe('- Remoto');
    });

    it('no lo recupera si no se sabe que es de esta', async () => {
      await conBorrador('- Uno', 0);
      expect(cuadro().value).toBe('- Remoto');
    });
  });

  it('sin sección en su sitio (el perfil tiene menos), sigue con el borrador y no deja guardar', async () => {
    await escribir('- Híbrido');
    fixture.destroy();
    await crear(null);

    expect(cuadro().value).toBe('- Híbrido');
    expect(elemento().querySelector('div[role="alert"]')).not.toBeNull();
    await pulsar('Guardar');
    http.expectNone('/api/perfil/secciones/1');
  });

  it('«Copiar mi texto» lo copia y dice qué hacer después', async () => {
    const escribirPortapapeles = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: escribirPortapapeles },
      configurable: true,
    });
    await escribir('- Híbrido');
    fixture.componentRef.setInput('seccion', { titulo: 'Experiencia', markdown: '- Acme' });
    await fixture.whenStable();

    await pulsar('Copiar mi texto');
    await fixture.whenStable();

    expect(escribirPortapapeles).toHaveBeenCalledWith('- Híbrido');
    expect(elemento().querySelector('[role="status"]')?.textContent).toContain(
      'Texto copiado. Ahora pulsa «Cancelar» y pégalo en la sección que toca.',
    );
  });

  it('perfil cambiado con la sección igual: su propio texto y «Actualizando…» mientras lee', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    await conflicto(
      'PerfilCambiado',
      'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
    );

    expect(botonGuardar().textContent?.trim()).toBe('Actualizando…');
    http.expectOne('/api/perfil').flush(crearPerfil({ hash: 'hash-2' }));
    await fixture.whenStable();

    // Hasta que no llega el hash nuevo, sigue el texto de la API
    expect(botonGuardar().textContent?.trim()).toBe('Guardar');
    expect(elemento().querySelector('[data-error-guardar]')?.textContent).toContain(
      'se está leyendo de nuevo.',
    );

    fixture.componentRef.setInput('hash', 'hash-2');
    await fixture.whenStable();
    expect(elemento().querySelector('[data-error-guardar]')?.textContent).toContain(
      'Mientras escribías, el perfil ha cambiado fuera de la app. Ya tienes la versión nueva y tu texto sigue aquí: pulsa «Guardar» otra vez.',
    );
  });

  it('el contador va unido al cuadro y solo se anuncia pasado el 90 %', async () => {
    const vivo = (): string =>
      elemento().querySelector('p.sr-only[aria-live]')?.textContent?.trim() ?? '';
    expect(cuadro().getAttribute('aria-describedby')).toContain('contador-1');
    expect(elemento().querySelector('#contador-1')?.textContent).toContain('8 de 20.000');
    expect(vivo()).toBe('');

    await escribir('a'.repeat(18_000));
    expect(vivo()).toBe('');

    await escribir('a'.repeat(19_000));
    expect(vivo()).toBe('Quedan 1.000 caracteres.');
  });

  it('tras «Dejar vacía» no guarda si mientras tanto se está releyendo el perfil', async () => {
    const respuesta = new Subject<boolean>();
    abrirDialogo.mockReturnValue({ afterClosed: () => respuesta });
    await escribir('');
    await pulsar('Guardar');

    expect(abrirDialogo.mock.lastCall![1].data.confirmar).toBe('Dejar vacía');
    servicio().cargar();
    respuesta.next(true);
    respuesta.complete();
    await fixture.whenStable();

    http.expectNone('/api/perfil/secciones/1');
    expect(elemento().querySelector('[data-error-guardar]')?.textContent).toContain(
      'El perfil se está actualizando. Pulsa «Guardar» otra vez en un momento.',
    );
    http.expectOne('/api/perfil').flush(crearPerfil());
  });

  it('por encima del máximo dice cuánto sobra', async () => {
    await escribir('a'.repeat(20_150));
    expect(elemento().querySelector('p.sr-only[aria-live]')?.textContent?.trim()).toBe(
      'Te sobran 150 caracteres.',
    );
  });

  it('en singular con un carácter de más o de menos', async () => {
    await escribir('a'.repeat(20_001));
    expect(elemento().querySelector('p.sr-only[aria-live]')?.textContent?.trim()).toBe(
      'Te sobra 1 carácter.',
    );
    await escribir('a'.repeat(19_999));
    expect(elemento().querySelector('p.sr-only[aria-live]')?.textContent?.trim()).toBe(
      'Queda 1 carácter.',
    );
  });

  it('con el texto mal, «Guardar» se ve desactivado, apunta al error y lleva al cuadro', async () => {
    await escribir('## Mal');

    expect(botonGuardar().getAttribute('aria-disabled')).toBe('true');
    expect(botonGuardar().getAttribute('aria-describedby')).toBe('error-texto-1');
    expect(elemento().querySelector('#error-texto-1')?.textContent).toContain(
      'La línea 1 («## Mal»)',
    );
    await pulsar('Guardar');
    http.expectNone('/api/perfil/secciones/1');
    expect(document.activeElement).toBe(cuadro());

    await escribir('### Bien');
    expect(botonGuardar().getAttribute('aria-disabled')).toBeNull();
    expect(botonGuardar().getAttribute('aria-describedby')).toBeNull();
  });

  it('si tras «el perfil ha cambiado» la sección ya no está, no pide «Guardar» otra vez', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');
    await conflicto(
      'PerfilCambiado',
      'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
    );
    http.expectOne('/api/perfil').flush(crearPerfil({ hash: 'hash-2', secciones: [] }));
    fixture.componentRef.setInput('seccion', null);
    fixture.componentRef.setInput('hash', 'hash-2');
    await fixture.whenStable();

    expect(elemento().querySelector('[data-error-guardar]')).toBeNull();
    expect(elemento().querySelector('div[role="alert"]')?.textContent).toContain(
      'ya no está en el mismo sitio',
    );
  });

  it('avisa de un cambio sin guardar en otra sección y ofrece ir a ella', async () => {
    servicio().cargar();
    http.expectOne('/api/perfil').flush(crearPerfil({ secciones: [SECCION_OTRA, SECCION] }));
    servicio().guardarBorrador({
      editor: 999,
      indice: 0,
      titulo: 'Experiencia',
      original: '- Acme',
      markdown: '- Acme y Globex',
    });
    await fixture.whenStable();
    let destino: number | undefined;
    fixture.componentInstance.irA.subscribe((i) => (destino = i));

    expect(elemento().textContent).toContain(
      'Tienes un cambio sin guardar en «Experiencia». Si escribes aquí, se perderá.',
    );
    await pulsar('Ir a «Experiencia»');
    expect(destino).toBe(0);

    // En cuanto se escribe aquí, el borrador pasa a ser este y el aviso se va
    await escribir('- Híbrido');
    expect(elemento().textContent).not.toContain('Tienes un cambio sin guardar');
  });

  it('con cambios aquí no ofrece ir a la otra sección, para no perder lo escrito', async () => {
    servicio().cargar();
    http.expectOne('/api/perfil').flush(crearPerfil({ secciones: [SECCION_OTRA, SECCION] }));
    await fixture.whenStable();
    await escribir('- Híbrido');
    // Un guardado de otra sección que falla después apunta su borrador encima del de este editor
    servicio().guardarBorrador({
      editor: 999,
      indice: 0,
      titulo: 'Experiencia',
      original: '- Acme',
      markdown: '- Acme y Globex',
    });
    await fixture.whenStable();

    expect(elemento().textContent).toContain('Tienes un cambio sin guardar en «Experiencia».');
    expect(elemento().textContent).not.toContain('Ir a «Experiencia»');
  });

  it('el error del texto dice qué línea es y cómo empieza, una sola vez', async () => {
    await escribir('- Remoto\n## Una sección con un título muy largo de verdad');

    expect(elemento().querySelector('mat-error')?.textContent?.trim()).toBe(
      'La línea 2 («## Una sección con un título m…») empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.',
    );
    // El contador sigue a la vista con el error
    expect(elemento().textContent).toContain('de 20.000 caracteres');
  });

  it('guardar la sección vacía pregunta antes', async () => {
    await escribir('   ');
    await pulsar('Guardar');

    expect(abrirDialogo.mock.lastCall![1].data).toEqual({
      titulo: '¿Dejar «Filtros de búsqueda» vacía?',
      mensaje: 'La sección se quedará sin texto en el perfil.',
      confirmar: 'Dejar vacía',
      cancelar: 'Seguir editando',
    });
    http.expectNone('/api/perfil/secciones/1');

    abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
    await pulsar('Guardar');
    expect(guardado().request.body.markdown).toBe('   ');
  });

  it('Ctrl+Intro y Ctrl+S guardan sin que el navegador haga lo suyo', async () => {
    await escribir('- Híbrido');
    const ctrlS = new KeyboardEvent('keydown', {
      key: 's',
      ctrlKey: true,
      bubbles: true,
      cancelable: true,
    });
    cuadro().dispatchEvent(ctrlS);
    await fixture.whenStable();

    expect(ctrlS.defaultPrevented).toBe(true);
    guardado().flush({}, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();

    const ctrlIntro = new KeyboardEvent('keydown', {
      key: 'Enter',
      ctrlKey: true,
      bubbles: true,
      cancelable: true,
    });
    cuadro().dispatchEvent(ctrlIntro);
    await fixture.whenStable();

    expect(ctrlIntro.defaultPrevented).toBe(true);
    guardado().flush(crearPerfil());
  });

  it('no abre dos diálogos de descartar a la vez', async () => {
    abrirDialogo.mockReturnValue({ afterClosed: () => new Subject<boolean>() });
    await escribir('- Híbrido');

    await pulsar('Cancelar');
    cuadro().dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));

    expect(abrirDialogo).toHaveBeenCalledTimes(1);
  });
});

// Con el MatDialog de verdad: Esc tiene que abrir la pregunta y dejarla abierta (sin que el mismo
// Esc, al subir hasta el documento, la cierre)
describe('EditorSeccion con el diálogo real', () => {
  it('Esc con cambios abre «¿Descartar los cambios?» y se queda abierto', async () => {
    TestBed.configureTestingModule({
      imports: [EditorSeccion],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(EditorSeccion);
    fixture.componentRef.setInput('indice', 0);
    fixture.componentRef.setInput('seccion', { titulo: 'Filtros', markdown: '- Remoto' });
    fixture.componentRef.setInput('hash', 'hash-1');
    const elemento = fixture.nativeElement as HTMLElement;
    document.body.appendChild(elemento);
    await fixture.whenStable();

    const cuadro = elemento.querySelector('textarea')!;
    cuadro.value = '- Híbrido';
    cuadro.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    // En Chrome, el overlay escucha Esc en el documento: si le llega este mismo, cierra el diálogo
    // nada más abrirlo. jsdom no lo reproduce, así que se comprueba que no le llega
    const enElDocumento = vi.fn();
    document.addEventListener('keydown', enElDocumento);
    cuadro.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }),
    );
    document.removeEventListener('keydown', enElDocumento);
    await fixture.whenStable();

    expect(enElDocumento).not.toHaveBeenCalled();
    const dialogo = TestBed.inject(MatDialog);
    expect(dialogo.openDialogs).toHaveLength(1);
    expect(document.querySelector('.cdk-overlay-container')?.textContent).toContain(
      '¿Descartar los cambios?',
    );
    dialogo.closeAll();
    elemento.remove();
  });
});
