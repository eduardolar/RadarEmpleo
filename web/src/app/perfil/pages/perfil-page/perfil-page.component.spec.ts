import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { firstValueFrom, isObservable, of } from 'rxjs';
import { AvisosService } from '../../../shared/services/avisos.service';
import { Perfil } from '../../interfaces/perfil.interface';
import { crearPerfil } from '../../utils/perfil-de-prueba';
import PerfilPageComponent from './perfil-page.component';

describe('PerfilPageComponent', () => {
  let fixture: ComponentFixture<PerfilPageComponent>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;

  const PERFIL: Perfil = crearPerfil({
    introduccion: 'Ficha **del equipo**.',
    secciones: [
      { titulo: 'Experiencia', markdown: '- Acme' },
      { titulo: 'Filtros de búsqueda (confirmados)', markdown: '- Remoto' },
    ],
  });

  async function abrir(): Promise<HTMLElement> {
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(false) }));
    TestBed.configureTestingModule({
      imports: [PerfilPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AvisosService, useValue: { exito: vi.fn(), error: vi.fn() } },
        { provide: MatDialog, useValue: { open: abrirDialogo } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PerfilPageComponent);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  afterEach(() => http.verify());

  it('enseña título, fecha, introducción y secciones; solo los filtros van abiertos', async () => {
    const elemento = await abrir();
    http.expectOne('/api/perfil').flush(PERFIL);
    await fixture.whenStable();

    expect(elemento.textContent).toContain('Perfil de ejemplo');
    expect(elemento.textContent).toContain('Actualizado el 6 nov 2026');
    expect(elemento.textContent).toContain('Para cambiarlo, díselo al equipo /empleo.');
    expect(elemento.querySelector('app-texto-markdown strong')?.textContent).toBe('del equipo');
    const secciones = [...elemento.querySelectorAll('details')];
    expect(secciones.map((s) => s.hasAttribute('open'))).toEqual([false, true]);
    expect(elemento.querySelector('details[open] li')?.textContent).toBe('Remoto');
    // Solo se lee: nada de botones para editar
    expect(elemento.querySelectorAll('button')).toHaveLength(0);
  });

  it('abre los filtros aunque el título no empiece por «Filtros»; sin filtros, la primera', async () => {
    const elemento = await abrir();
    http.expectOne('/api/perfil').flush({
      ...PERFIL,
      secciones: [
        { titulo: 'Experiencia', markdown: '- Acme' },
        { titulo: '3. Mis filtros', markdown: '- Remoto' },
      ],
    });
    await fixture.whenStable();
    expect([...elemento.querySelectorAll('details')].map((s) => s.open)).toEqual([false, true]);

    TestBed.resetTestingModule();
    const otra = await abrir();
    http.expectOne('/api/perfil').flush({
      ...PERFIL,
      secciones: [
        { titulo: 'Experiencia', markdown: '- Acme' },
        { titulo: 'Notas', markdown: '- Nada' },
      ],
    });
    await fixture.whenStable();
    expect([...otra.querySelectorAll('details')].map((s) => s.open)).toEqual([true, false]);
  });

  it('si no lo encuentra, lo dice y deja reintentar', async () => {
    const elemento = await abrir();
    http
      .expectOne('/api/perfil')
      .flush(
        { detail: 'No encuentro tu carpeta Curriculum.' },
        { status: 409, statusText: 'Conflict' },
      );
    await fixture.whenStable();

    expect(elemento.querySelector('[role="alert"]')?.textContent).toContain(
      'No encuentro tu carpeta Curriculum.',
    );
    elemento.querySelector<HTMLButtonElement>('[role="alert"] button')!.click();
    http.expectOne('/api/perfil').flush(PERFIL);
  });

  describe('editar desde el PC', () => {
    const EDITABLE = crearPerfil({ ...PERFIL, editable: true });
    let elemento: HTMLElement;

    beforeEach(async () => {
      elemento = await abrir();
      document.body.appendChild(elemento);
      http.expectOne('/api/perfil').flush(EDITABLE);
      await fixture.whenStable();
    });

    afterEach(() => elemento.remove());

    function botonEditar(indice: number): HTMLButtonElement {
      return elemento.querySelector<HTMLButtonElement>(`#editar-seccion-${indice}`)!;
    }

    async function pulsar(boton: HTMLButtonElement): Promise<void> {
      boton.click();
      await fixture.whenStable();
    }

    async function escribir(texto: string): Promise<void> {
      const cuadro = elemento.querySelector('textarea')!;
      cuadro.value = texto;
      cuadro.dispatchEvent(new Event('input'));
      await fixture.whenStable();
    }

    function botonGuardar(): HTMLButtonElement {
      return elemento.querySelector<HTMLButtonElement>('app-editor-seccion button[type="submit"]')!;
    }

    function guardado(indice: number): ReturnType<HttpTestingController['expectOne']> {
      return http.expectOne(
        (r) => r.method === 'PUT' && r.url === `/api/perfil/secciones/${indice}`,
      );
    }

    function puedeSalir(): boolean | Promise<boolean> {
      const respuesta = fixture.componentInstance.puedeSalir();
      return isObservable(respuesta) ? firstValueFrom(respuesta) : respuesta;
    }

    it('cada sección tiene su «Editar» y lo explica arriba', () => {
      expect(botonEditar(0).getAttribute('aria-label')).toBe('Editar «Experiencia»');
      expect(botonEditar(1).getAttribute('aria-label')).toBe(
        'Editar «Filtros de búsqueda (confirmados)»',
      );
      expect(elemento.textContent).toContain(
        'Puedes cambiar el texto de cada sección con «Editar».',
      );
    });

    it('solo una sección a la vez: las demás esperan y dicen por qué', async () => {
      await pulsar(botonEditar(1));

      expect(elemento.querySelectorAll('app-editor-seccion')).toHaveLength(1);
      expect(document.activeElement).toBe(elemento.querySelector('textarea'));
      expect(elemento.querySelector('textarea')?.value).toBe('- Remoto');
      expect(botonEditar(1)).toBeNull();
      expect(botonEditar(0).getAttribute('aria-disabled')).toBe('true');
      expect(botonEditar(0).getAttribute('aria-describedby')).toBe('editar-espera-0');
      expect(elemento.querySelector('#editar-espera-0')?.textContent).toContain(
        'Termina antes la sección que estás editando.',
      );

      await pulsar(botonEditar(0));
      expect(elemento.querySelectorAll('app-editor-seccion')).toHaveLength(1);
    });

    it('guardar con éxito cierra el editor, pinta lo nuevo y devuelve el foco', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());
      const peticion = guardado(1);
      expect(peticion.request.body).toEqual({
        hash: 'hash-1',
        titulo: 'Filtros de búsqueda (confirmados)',
        markdown: '- Híbrido',
      });
      peticion.flush(
        crearPerfil({
          ...EDITABLE,
          hash: 'hash-2',
          secciones: [EDITABLE.secciones[0], { ...EDITABLE.secciones[1], markdown: '- Híbrido' }],
        }),
      );
      await fixture.whenStable();

      expect(elemento.querySelector('app-editor-seccion')).toBeNull();
      expect(elemento.querySelector('details[open] li')?.textContent).toBe('Híbrido');
      expect(document.activeElement).toBe(botonEditar(1));
      expect(botonEditar(0).getAttribute('aria-disabled')).toBeNull();
    });

    it('el aviso de un guardado se queda a la vista arriba', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());
      guardado(1).flush({ ...EDITABLE, aviso: 'Otro programa lo ha cambiado justo después.' });
      await fixture.whenStable();

      expect(elemento.querySelector('[role="alert"]')?.textContent).toContain(
        'Otro programa lo ha cambiado justo después.',
      );
    });

    it('si se guardó sin comprobar, lo dice arriba, cierra el editor y vuelve a leer', async () => {
      await pulsar(botonEditar(0));
      await escribir('- Acme y Globex');
      await pulsar(botonGuardar());
      guardado(0).flush(
        {
          detail: 'Se ha guardado, pero no lo puedo volver a leer.',
          codigo: 'GuardadoSinComprobar',
        },
        { status: 409, statusText: 'Conflict' },
      );
      await fixture.whenStable();
      http.expectOne('/api/perfil').flush(EDITABLE);
      await fixture.whenStable();

      expect(elemento.querySelector('app-editor-seccion')).toBeNull();
      expect(elemento.querySelector('[role="alert"]')?.textContent).toContain(
        'Se ha guardado, pero no lo puedo volver a leer.',
      );
    });

    it('si el perfil ha cambiado, lo vuelve a leer, conserva lo escrito y guarda con el hash nuevo', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());
      guardado(1).flush(
        {
          detail: 'El perfil ha cambiado desde que lo abriste. Vuelvo a leerlo.',
          codigo: 'PerfilCambiado',
        },
        { status: 409, statusText: 'Conflict' },
      );
      await fixture.whenStable();
      http.expectOne('/api/perfil').flush(
        crearPerfil({
          ...EDITABLE,
          hash: 'hash-2',
          secciones: [EDITABLE.secciones[0], { ...EDITABLE.secciones[1], markdown: '- Madrid' }],
        }),
      );
      await fixture.whenStable();

      expect(elemento.querySelector('textarea')?.value).toBe('- Híbrido');
      expect(elemento.querySelector('[data-error-guardar]')?.textContent).toContain(
        'El perfil ha cambiado desde que lo abriste. Vuelvo a leerlo.',
      );
      expect(elemento.querySelector('app-editor-seccion [role="status"]')?.textContent).toContain(
        'Esta sección ha cambiado fuera de la app',
      );

      await pulsar(botonGuardar());
      const otra = guardado(1);
      expect(otra.request.body.hash).toBe('hash-2');
      otra.flush(crearPerfil({ ...EDITABLE, hash: 'hash-3' }));
    });

    it('con cambios sin guardar, salir de la página pregunta; sin cambios, no', async () => {
      expect(await puedeSalir()).toBe(true);

      await pulsar(botonEditar(1));
      expect(await puedeSalir()).toBe(true);
      await escribir('- Híbrido');

      expect(await puedeSalir()).toBe(false);
      expect(abrirDialogo).toHaveBeenCalledTimes(1);

      const cierre = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(cierre);
      expect(cierre.defaultPrevented).toBe(true);
    });
  });

  it('desde el PC, si el archivo no se puede guardar, lo dice una vez y no ofrece «Editar»', async () => {
    const elemento = await abrir();
    http.expectOne('/api/perfil').flush(
      crearPerfil({
        ...PERFIL,
        editable: true,
        demasiadoLargo: true,
        noGuardable:
          'El perfil pasa de 60.000 caracteres y la app no lo puede guardar. Acórtalo a mano para poder editarlo aquí.',
      }),
    );
    await fixture.whenStable();

    expect(elemento.textContent).toContain(
      'Ahora no se puede editar desde aquí. El perfil pasa de 60.000 caracteres',
    );
    expect(elemento.querySelectorAll('button')).toHaveLength(0);
  });
});
