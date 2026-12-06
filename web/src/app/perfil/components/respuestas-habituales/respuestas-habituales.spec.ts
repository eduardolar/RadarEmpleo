import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { AvisosService } from '../../../shared/services/avisos.service';
import { Perfil, RespuestaHabitual } from '../../interfaces/perfil.interface';
import { PerfilService } from '../../services/perfil.service';
import { crearPerfil } from '../../utils/perfil-de-prueba';
import { RespuestasHabituales } from './respuestas-habituales';

describe('RespuestasHabituales', () => {
  let fixture: ComponentFixture<RespuestasHabituales>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };

  const RESPUESTAS: RespuestaHabitual[] = [
    { pregunta: 'Disponibilidad', respuesta: 'Inmediata' },
    { pregunta: '¿Tienes carnet de conducir?', respuesta: 'Sí, B' },
  ];

  function perfilCon(respuestas: RespuestaHabitual[], cambios: Partial<Perfil> = {}): Perfil {
    return crearPerfil({
      editable: true,
      secciones: [
        { titulo: 'Filtros de búsqueda', markdown: '- Remoto' },
        { titulo: 'Respuestas habituales de formularios', markdown: '' },
      ],
      respuestasHabituales: { indice: 1, respuestas, motivoSoloTexto: null },
      ...cambios,
    });
  }

  async function crear(perfil: Perfil, editable: boolean): Promise<void> {
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [RespuestasHabituales],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AvisosService, useValue: avisos },
        { provide: MatDialog, useValue: { open: () => ({ afterClosed: () => of(true) }) } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(PerfilService).cargar();
    http.expectOne('/api/perfil').flush(perfil);
    fixture = TestBed.createComponent(RespuestasHabituales);
    fixture.componentRef.setInput('editable', editable);
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    await fixture.whenStable();
  }

  afterEach(() => {
    http.verify();
    (fixture.nativeElement as HTMLElement).remove();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function boton(texto: string): HTMLButtonElement {
    return [...elemento().querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === texto || b.getAttribute('aria-label') === texto,
    )!;
  }

  async function pulsar(texto: string): Promise<void> {
    boton(texto).click();
    await fixture.whenStable();
  }

  async function escribir(id: string, texto: string): Promise<void> {
    const campo = elemento().querySelector<HTMLInputElement>(`#${id}`)!;
    campo.value = texto;
    campo.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  function guardado(): ReturnType<HttpTestingController['expectOne']> {
    return http.expectOne(
      (r) => r.method === 'PUT' && r.url === '/api/perfil/respuestas-habituales',
    );
  }

  it('en solo lectura enseña la lista sin botones ni campos', async () => {
    await crear(perfilCon(RESPUESTAS, { editable: false }), false);

    const items = elemento().querySelectorAll('li');
    expect(items.length).toBe(2);
    expect(items[0].textContent).toContain('Disponibilidad');
    expect(items[0].textContent).toContain('Inmediata');
    expect(elemento().querySelectorAll('button').length).toBe(0);
    expect(elemento().querySelector('input')).toBeNull();
  });

  it('sin respuestas lo dice', async () => {
    await crear(perfilCon([], { editable: false }), false);

    expect(elemento().textContent).toContain('Todavía no tienes respuestas habituales.');
  });

  it('con otras líneas en la sección enseña el motivo y no la lista', async () => {
    await crear(
      perfilCon(RESPUESTAS, {
        respuestasHabituales: {
          indice: 1,
          respuestas: RESPUESTAS,
          motivoSoloTexto: 'La sección tiene líneas que no son respuestas. Edítala como texto.',
        },
      }),
      true,
    );

    expect(elemento().querySelector('[role="note"]')?.textContent).toContain('Edítala como texto.');
    expect(elemento().querySelector('li')).toBeNull();
    expect(elemento().querySelector('button')).toBeNull();

    // En el móvil no se puede editar como texto: no se pide
    fixture.componentRef.setInput('editable', false);
    await fixture.whenStable();
    expect(elemento().querySelector('[role="note"]')?.textContent?.trim()).toBe(
      'La sección tiene líneas que no son respuestas.',
    );
  });

  it('añade, edita y borra en la lista y «Guardar» la manda entera con el hash', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    expect(boton('Guardar').getAttribute('aria-disabled')).toBe('true');

    await pulsar('Añadir');
    expect(document.activeElement?.id).toBe('pregunta-habitual');
    await escribir('pregunta-habitual', '  Preaviso: ');
    await escribir('respuesta-habitual', ' 15 días ');
    await pulsar('Aceptar');
    expect(document.activeElement?.id).toBe('editar-respuesta-2');
    let guardadas: string | undefined;
    fixture.componentInstance.guardadas.subscribe((titulo) => (guardadas = titulo));

    await pulsar('Editar «Disponibilidad»');
    expect(elemento().querySelector<HTMLInputElement>('#pregunta-habitual')?.value).toBe(
      'Disponibilidad',
    );
    await escribir('respuesta-habitual', 'En un mes');
    await pulsar('Aceptar');

    await pulsar('Borrar «¿Tienes carnet de conducir?»');
    expect(document.activeElement?.id).toBe('editar-respuesta-1');

    await pulsar('Guardar');
    const peticion = guardado();
    const lista = [
      { pregunta: 'Disponibilidad', respuesta: 'En un mes' },
      { pregunta: 'Preaviso', respuesta: '15 días' },
    ];
    expect(peticion.request.body).toEqual({ hash: 'hash-1', respuestas: lista });
    peticion.flush(perfilCon(lista, { hash: 'hash-2' }));
    await fixture.whenStable();

    expect(avisos.exito).toHaveBeenCalledWith('Respuestas habituales guardadas.');
    expect(guardadas).toBe('Respuestas habituales de formularios');
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(false);
    expect(boton('Guardar').getAttribute('aria-disabled')).toBe('true');
  });

  it('comprueba la pregunta al aceptar: vacía, larga, con asteriscos, «\\» al final o repetida', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Añadir');

    const casos: [string, string][] = [
      ['', 'La pregunta está vacía.'],
      [' : ', 'La pregunta está vacía.'],
      ['a'.repeat(201), 'La pregunta no puede pasar de 200 caracteres.'],
      ['**Carnet**', 'La pregunta no puede llevar asteriscos.'],
      ['Carnet \\', 'La pregunta no puede acabar en «\\».'],
      ['disponibilidad', 'Ya tienes otra respuesta con esta pregunta.'],
    ];
    for (const [pregunta, mensaje] of casos) {
      await escribir('pregunta-habitual', pregunta);
      await escribir('respuesta-habitual', 'Sí');
      await pulsar('Aceptar');
      expect(elemento().querySelector('mat-error')?.textContent?.trim()).toBe(mensaje);
      expect(document.activeElement?.id).toBe('pregunta-habitual');
    }
    expect(elemento().querySelectorAll('li').length).toBe(3);

    // Se mide sin lo que la API quita: espacios y «:» del final
    await escribir('pregunta-habitual', ` ${'a'.repeat(200)}: `);
    await escribir('respuesta-habitual', ` ${'r'.repeat(1000)} `);
    expect(elemento().querySelector('mat-error')).toBeNull();
    await escribir('respuesta-habitual', 'r'.repeat(1001));
    expect(elemento().querySelector('mat-error')?.textContent?.trim()).toBe(
      'La respuesta no puede pasar de 1.000 caracteres.',
    );

    await pulsar('Cancelar');
    expect(document.activeElement?.id).toBe('anadir-respuesta');
    expect(elemento().querySelectorAll('li').length).toBe(2);
  });

  it('los contadores no cuentan lo que la validación quita', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Añadir');
    await escribir('pregunta-habitual', '  Preaviso:  ');
    await escribir('respuesta-habitual', '  Inmediata  ');

    const contadores = [...elemento().querySelectorAll('.mat-mdc-form-field-hint-end')].map((h) =>
      h.textContent?.trim(),
    );
    expect(contadores).toEqual(['8 de 200', '9 de 1.000']);
  });

  it('Intro en la respuesta la acepta sin meter un salto de línea', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Editar «Disponibilidad»');
    await escribir('respuesta-habitual', 'En un mes');

    const intro = new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true });
    elemento().querySelector('#respuesta-habitual')!.dispatchEvent(intro);
    await fixture.whenStable();

    expect(intro.defaultPrevented).toBe(true);
    expect(elemento().querySelector('form')).toBeNull();
    expect(elemento().querySelector('li')?.textContent).toContain('En un mes');
    expect(document.activeElement?.id).toBe('editar-respuesta-0');
  });

  it('Intro en la pregunta pasa a la respuesta sin enviar ni enseñar errores', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Añadir');
    await escribir('pregunta-habitual', 'Preaviso');

    const intro = new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true });
    elemento().querySelector('#pregunta-habitual')!.dispatchEvent(intro);
    await fixture.whenStable();

    expect(intro.defaultPrevented).toBe(true);
    expect(document.activeElement?.id).toBe('respuesta-habitual');
    expect(elemento().querySelector('form')).not.toBeNull();
    expect(elemento().querySelector('mat-error')).toBeNull();
    expect(elemento().querySelectorAll('li').length).toBe(3);
  });

  it('Esc cierra la respuesta sin cambiarla y el foco vuelve a su «Editar»', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Editar «¿Tienes carnet de conducir?»');
    await escribir('pregunta-habitual', 'Carnet');

    const esc = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true });
    elemento().querySelector('#pregunta-habitual')!.dispatchEvent(esc);
    await fixture.whenStable();

    expect(esc.defaultPrevented).toBe(true);
    expect(elemento().querySelector('form')).toBeNull();
    expect(elemento().querySelectorAll('li')[1].textContent).toContain('¿Tienes carnet');
    expect(document.activeElement?.id).toBe('editar-respuesta-1');
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(false);
  });

  it('con una respuesta abierta la lista no se mueve al releer; al cerrarla sin cambios, se pone al día', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Editar «Disponibilidad»');

    TestBed.inject(PerfilService).cargar();
    http.expectOne('/api/perfil').flush(perfilCon([RESPUESTAS[1]], { hash: 'hash-2' }));
    await fixture.whenStable();
    expect(elemento().querySelectorAll('li').length).toBe(2);

    await pulsar('Cancelar');
    expect(elemento().querySelectorAll('li').length).toBe(1);
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(false);
  });

  it('con 40 respuestas no deja añadir otra', async () => {
    const llena = Array.from({ length: 40 }, (_, i) => ({ pregunta: `P${i}`, respuesta: 'R' }));
    await crear(perfilCon(llena), true);

    expect(boton('Añadir').getAttribute('aria-disabled')).toBe('true');
    expect(elemento().textContent).toContain('Ya tienes 40, el máximo.');
    await pulsar('Añadir');
    expect(elemento().querySelector('form')).toBeNull();
  });

  it('enseña el total y, si pasa de 20.000 caracteres, no lo manda y lo dice encima', async () => {
    const largas = Array.from({ length: 20 }, (_, i) => ({
      pregunta: `P${i}`,
      respuesta: 'r'.repeat(980),
    }));
    await crear(perfilCon(largas), true);
    expect(elemento().textContent).toContain('20 de 40 respuestas');
    // Cada línea es «- **P0**: rrr…» y van unidas por saltos, como en el archivo
    expect(elemento().textContent).toContain('19.829 de 20.000 caracteres en total');

    await pulsar('Añadir');
    await escribir('pregunta-habitual', 'Otra');
    await escribir('respuesta-habitual', 'r'.repeat(200));
    await pulsar('Aceptar');
    await pulsar('Guardar');

    expect(elemento().querySelector('[data-error-respuestas]')?.textContent).toContain(
      'como mucho 20.000 caracteres entre todas.',
    );
    http.expectNone('/api/perfil/respuestas-habituales');
  });

  it('si el perfil ha cambiado, lo dice, lo vuelve a leer y guarda lo escrito con el hash nuevo', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Borrar «Disponibilidad»');
    await pulsar('Guardar');

    guardado().flush(
      { detail: 'El perfil ha cambiado; se está leyendo de nuevo.', codigo: 'PerfilCambiado' },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    expect(boton('Actualizando…')).toBeDefined();
    http.expectOne('/api/perfil').flush(perfilCon(RESPUESTAS, { hash: 'hash-2' }));
    await fixture.whenStable();

    const error = elemento().querySelector('[data-error-respuestas]');
    expect(error?.textContent).toContain('pulsa «Guardar» otra vez');
    expect(document.activeElement).toBe(error);
    expect(elemento().querySelectorAll('li').length).toBe(1);

    await pulsar('Guardar');
    const peticion = guardado();
    expect(peticion.request.body).toEqual({ hash: 'hash-2', respuestas: [RESPUESTAS[1]] });
    peticion.flush(perfilCon([RESPUESTAS[1]], { hash: 'hash-3' }));
  });

  it('si tras un 409 las respuestas han cambiado fuera, lo avisa una vez y al guardar manda la lista propia', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Borrar «Disponibilidad»');
    await pulsar('Guardar');
    guardado().flush(
      { detail: 'El perfil ha cambiado.', codigo: 'PerfilCambiado' },
      { status: 409, statusText: 'Conflict' },
    );
    const fuera = [...RESPUESTAS, { pregunta: 'Idiomas', respuesta: 'Inglés B2' }];
    http.expectOne('/api/perfil').flush(perfilCon(fuera, { hash: 'hash-2' }));
    await fixture.whenStable();

    // Un solo aviso, el del error (que tiene el foco), con lo que se pisaría al guardar
    expect(elemento().querySelector('[data-error-respuestas]')?.textContent?.trim()).toBe(
      'Mientras editabas, estas respuestas han cambiado fuera de la app (1 nueva). Tu lista sigue aquí: si pulsas «Guardar» otra vez, sustituye a la que hay ahora.',
    );
    expect(elemento().querySelector('[role="status"]')?.textContent?.trim()).toBe('');
    expect(elemento().querySelectorAll('li').length).toBe(1);

    await pulsar('Guardar');
    const peticion = guardado();
    expect(peticion.request.body).toEqual({ hash: 'hash-2', respuestas: [RESPUESTAS[1]] });
    peticion.flush(perfilCon([RESPUESTAS[1]], { hash: 'hash-3' }));
    await fixture.whenStable();
    expect(elemento().querySelector('[role="status"]')?.textContent?.trim()).toBe('');
  });

  it('si las respuestas cambian fuera mientras se editan, avisa de cuántas son nuevas, quitadas o cambiadas', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Borrar «Disponibilidad»');

    TestBed.inject(PerfilService).cargar();
    http.expectOne('/api/perfil').flush(
      perfilCon(
        [
          { pregunta: '¿Tienes carnet de conducir?', respuesta: 'Sí, B y C' },
          { pregunta: 'Idiomas', respuesta: 'Inglés B2' },
          { pregunta: 'Preaviso', respuesta: '15 días' },
        ],
        { hash: 'hash-2' },
      ),
    );
    await fixture.whenStable();

    expect(elemento().querySelector('[role="status"]')?.textContent?.trim()).toBe(
      'Estas respuestas han cambiado fuera de la app mientras las editabas (2 nuevas, 1 quitada y 1 cambiada). Si guardas, tu lista sustituye a la que hay ahora.',
    );
    expect(elemento().querySelector('[data-error-respuestas]')).toBeNull();
  });

  it('un 400 de una respuesta la abre con el mensaje junto a su campo', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Borrar «Disponibilidad»');
    await pulsar('Guardar');

    guardado().flush(
      { errors: { 'respuestas[0].respuesta': ['La respuesta 1 tiene un carácter invisible.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(elemento().querySelector<HTMLTextAreaElement>('#respuesta-habitual')?.value).toBe(
      'Sí, B',
    );
    expect(elemento().querySelector('mat-error')?.textContent?.trim()).toBe(
      'La respuesta 1 tiene un carácter invisible.',
    );
    expect(document.activeElement?.id).toBe('respuesta-habitual');
    expect(elemento().querySelector('[data-error-respuestas]')).toBeNull();
  });

  it('el 400 de toda la lista va encima de la lista', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Borrar «Disponibilidad»');
    await pulsar('Guardar');

    guardado().flush(
      { errors: { respuestas: ['Como mucho puedes guardar 40 respuestas habituales.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(elemento().querySelector('[data-error-respuestas]')?.textContent).toContain(
      'Como mucho puedes guardar 40 respuestas habituales.',
    );
    expect(elemento().querySelector('form')).toBeNull();
  });

  it('si el editor se vuelve a crear, recupera la lista sin guardar; sin cambios, no deja borrador', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Borrar «Disponibilidad»');

    fixture.destroy();
    fixture = TestBed.createComponent(RespuestasHabituales);
    fixture.componentRef.setInput('editable', true);
    await fixture.whenStable();
    expect(elemento().querySelectorAll('li').length).toBe(1);
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(true);

    await pulsar('Guardar');
    guardado().flush(perfilCon([RESPUESTAS[1]], { hash: 'hash-2' }));
    expect(TestBed.inject(PerfilService).borradorRespuestas()).toBeNull();

    await pulsar('Editar «¿Tienes carnet de conducir?»');
    fixture.destroy();
    expect(TestBed.inject(PerfilService).borradorRespuestas()).toBeNull();
  });

  it('«Descartar cambios» vuelve a la lista leída', async () => {
    await crear(perfilCon(RESPUESTAS), true);
    await pulsar('Borrar «Disponibilidad»');
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(true);

    await pulsar('Descartar cambios');

    expect(elemento().querySelectorAll('li').length).toBe(2);
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(false);
  });
});
