import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { AvisosService } from '../../../shared/services/avisos.service';
import { crearPerfil } from '../../utils/perfil-de-prueba';
import { EditorSeccion } from './editor-seccion';

describe('EditorSeccion', () => {
  let fixture: ComponentFixture<EditorSeccion>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let cerrado: number;

  const SECCION = { titulo: 'Filtros de búsqueda', markdown: '- Remoto' };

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
      'La línea 2 empieza por «#» o «##», que en el perfil son títulos. Para un apartado dentro de la sección usa «###».',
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
    expect(elemento().textContent).toContain('Guardando...');
    expect(fixture.componentInstance.hayCambiosSinGuardar()).toBe(false);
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
    await conflicto('PerfilOcupado', 'Claude está trabajando con tu perfil. Prueba en un momento.');

    const alerta = elemento().querySelector<HTMLElement>('[data-error-guardar]')!;
    expect(alerta.getAttribute('role')).toBe('alert');
    expect(alerta.textContent).toContain('Claude está trabajando con tu perfil.');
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
      'El perfil ha cambiado desde que lo abriste. Vuelvo a leerlo.',
    );

    expect(elemento().querySelector('[data-error-guardar]')?.textContent).toContain(
      'El perfil ha cambiado desde que lo abriste. Vuelvo a leerlo.',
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
      confirmar: 'Descartar',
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
    expect(elemento().querySelector('p[role="alert"]')?.textContent).toContain(
      'en este sitio ya hay otra sección',
    );
    await pulsar('Guardar');
    http.expectNone('/api/perfil/secciones/1');
    expect(cuadro().value).toBe('- Híbrido');
  });

  it('si se destruye mientras guarda, el guardado sigue y un error sale como aviso', async () => {
    await escribir('- Híbrido');
    await pulsar('Guardar');

    fixture.destroy();
    const peticion = guardado();
    expect(peticion.cancelled).toBe(false);
    peticion.flush(
      { detail: 'Claude está trabajando.', codigo: 'PerfilOcupado' },
      {
        status: 409,
        statusText: 'Conflict',
      },
    );

    expect(avisos.error).toHaveBeenCalledWith('Claude está trabajando.');
  });
});
