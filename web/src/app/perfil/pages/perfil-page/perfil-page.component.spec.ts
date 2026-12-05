import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { firstValueFrom, isObservable, of } from 'rxjs';
import { AvisosService } from '../../../shared/services/avisos.service';
import { PerfilService } from '../../services/perfil.service';
import { Perfil } from '../../interfaces/perfil.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { PropuestasPerfil } from '../../interfaces/propuestas-perfil.interface';
import { crearPerfil } from '../../utils/perfil-de-prueba';
import { crearPropuesta, crearPropuestas } from '../../utils/propuestas-de-prueba';
import PerfilPageComponent from './perfil-page.component';

describe('PerfilPageComponent', () => {
  let fixture: ComponentFixture<PerfilPageComponent>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };

  const PERFIL: Perfil = crearPerfil({
    introduccion: 'Ficha **del equipo**.',
    secciones: [
      { titulo: 'Experiencia', markdown: '- Acme' },
      { titulo: 'Filtros de búsqueda (confirmados)', markdown: '- Remoto' },
    ],
  });

  async function abrir(): Promise<HTMLElement> {
    avisos = { exito: vi.fn(), error: vi.fn() };
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(false) }));
    TestBed.configureTestingModule({
      imports: [PerfilPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AvisosService, useValue: avisos },
        { provide: MatDialog, useValue: { open: abrirDialogo } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PerfilPageComponent);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  afterEach(() => http.verify());

  /**
   * Con el perfil editable sale «Mejorar el perfil con Claude», que pide la última tanda de
   * propuestas y si hay agentes (aquí, sin ninguna y sin agentes: lo suyo se prueba en su spec)
   */
  function responderMejorar(tanda: PropuestasPerfil | null = null): void {
    const propuestas = http.expectOne('/api/perfil/propuestas');
    if (tanda) {
      propuestas.flush(tanda);
    } else {
      propuestas.flush(null, { status: 204, statusText: 'No Content' });
    }
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
  }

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
        { detail: 'No se encuentra la carpeta Curriculum.' },
        { status: 409, statusText: 'Conflict' },
      );
    await fixture.whenStable();

    expect(elemento.querySelector('[role="alert"]')?.textContent).toContain(
      'No se encuentra la carpeta Curriculum.',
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
      responderMejorar();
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
        'Antes guarda o cancela «Filtros de búsqueda (confirmados)».',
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

      const aviso = elemento.querySelector<HTMLElement>('[data-aviso-guardado]')!;
      expect(aviso.getAttribute('role')).toBe('alert');
      expect(aviso.textContent).toContain('Otro programa lo ha cambiado justo después.');
      // Hay que leerlo: el foco va ahí y no al botón «Editar»
      expect(document.activeElement).toBe(aviso);
    });

    it('si al cerrar ya no hay «Editar», el foco va al título de la página', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());
      guardado(1).flush({ ...EDITABLE, noGuardable: 'El perfil pasa de 60.000 caracteres.' });
      await fixture.whenStable();

      expect(botonEditar(1)).toBeNull();
      expect(document.activeElement).toBe(elemento.querySelector('h1'));
    });

    it('si al volver a leer falla, el perfil y lo escrito siguen a la vista con el error', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());
      guardado(1).flush(
        { detail: 'El perfil ha cambiado.', codigo: 'PerfilCambiado' },
        { status: 409, statusText: 'Conflict' },
      );
      await fixture.whenStable();
      http.expectOne('/api/perfil').flush(null, { status: 0, statusText: 'Unknown Error' });
      await fixture.whenStable();

      expect(elemento.textContent).toContain('No se puede conectar con RadarEmpleo');
      expect(elemento.querySelector('textarea')?.value).toBe('- Híbrido');
    });

    it('si la sección se ha movido, el editor se va con ella y conserva lo escrito', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      fixture.componentInstance['perfilService'].cargar();
      http.expectOne('/api/perfil').flush(
        crearPerfil({
          ...EDITABLE,
          hash: 'hash-2',
          secciones: [
            EDITABLE.secciones[1],
            { titulo: 'Nueva', markdown: '- Algo' },
            EDITABLE.secciones[0],
          ],
        }),
      );
      await fixture.whenStable();

      const editor = elemento.querySelectorAll('app-seccion-plegable')[0];
      expect(editor.querySelector('textarea')?.value).toBe('- Híbrido');
      expect(elemento.querySelectorAll('app-editor-seccion')).toHaveLength(1);

      await pulsar(botonGuardar());
      expect(guardado(0).request.body).toEqual({
        hash: 'hash-2',
        titulo: 'Filtros de búsqueda (confirmados)',
        markdown: '- Híbrido',
      });
    });

    async function releer(secciones: { titulo: string; markdown: string }[]): Promise<void> {
      TestBed.inject(PerfilService).cargar();
      http.expectOne('/api/perfil').flush(crearPerfil({ ...EDITABLE, hash: 'hash-2', secciones }));
      await fixture.whenStable();
    }

    it('si la sección baja de sitio, el editor la sigue con lo escrito', async () => {
      await pulsar(botonEditar(0));
      await escribir('- Acme y Globex');
      await releer([
        { titulo: 'Nueva', markdown: '- Algo' },
        EDITABLE.secciones[1],
        EDITABLE.secciones[0],
      ]);

      const secciones = elemento.querySelectorAll('app-seccion-plegable');
      expect(secciones[2].querySelector('textarea')?.value).toBe('- Acme y Globex');
      expect(elemento.querySelectorAll('app-editor-seccion')).toHaveLength(1);
      await pulsar(botonGuardar());
      expect(guardado(2).request.body.titulo).toBe('Experiencia');
    });

    it('si la sección se mueve sin cambios, el editor la sigue', async () => {
      await pulsar(botonEditar(1));
      await releer([EDITABLE.secciones[1], EDITABLE.secciones[0]]);

      const secciones = elemento.querySelectorAll('app-seccion-plegable');
      expect(secciones[0].querySelector('textarea')?.value).toBe('- Remoto');
      expect(elemento.querySelectorAll('app-editor-seccion')).toHaveLength(1);
    });

    it('con títulos repetidos sigue a la que conserva su texto; si no se sabe cuál, no deja guardar', async () => {
      const notas = (markdown: string) => ({ titulo: 'Notas', markdown });
      TestBed.inject(PerfilService).cargar();
      http
        .expectOne('/api/perfil')
        .flush(crearPerfil({ ...EDITABLE, secciones: [notas('- A'), notas('- B')] }));
      await fixture.whenStable();
      await pulsar(botonEditar(1));
      await escribir('- B y más');

      await releer([notas('- Nueva'), notas('- A'), notas('- B')]);
      expect(
        elemento.querySelectorAll('app-seccion-plegable')[2].querySelector('textarea')?.value,
      ).toBe('- B y más');

      // Ya no hay ninguna con su texto de antes: no se sabe cuál es
      await releer([notas('- A'), notas('- X'), notas('- Y')]);
      expect(elemento.querySelector('textarea')?.value).toBe('- B y más');
      expect(elemento.querySelector('app-editor-seccion div[role="alert"]')).not.toBeNull();
    });

    describe('con dos secciones idénticas (mismo título y texto)', () => {
      const igual = { titulo: 'Notas', markdown: '- Igual' };

      async function editarLaSegunda(): Promise<void> {
        TestBed.inject(PerfilService).cargar();
        http
          .expectOne('/api/perfil')
          .flush(crearPerfil({ ...EDITABLE, secciones: [igual, igual] }));
        await fixture.whenStable();
        await pulsar(botonEditar(1));
        await escribir('- Igual y más');
      }

      it('al volver a leerlo igual, el editor sigue en la suya y deja guardar', async () => {
        await editarLaSegunda();
        await releer([igual, igual]);

        const secciones = elemento.querySelectorAll('app-seccion-plegable');
        expect(secciones[1].querySelector('textarea')?.value).toBe('- Igual y más');
        expect(elemento.querySelector('app-editor-seccion div[role="alert"]')).toBeNull();
      });

      it('si cambia el texto de la suya, no salta a la otra', async () => {
        await editarLaSegunda();
        await releer([igual, { ...igual, markdown: '- Cambiada fuera' }]);

        const secciones = elemento.querySelectorAll('app-seccion-plegable');
        expect(secciones[1].querySelector('textarea')?.value).toBe('- Igual y más');
        expect(secciones[0].querySelector('app-editor-seccion')).toBeNull();
      });
    });

    it('desde el aviso de un cambio sin guardar en otra sección, pasa a editarla', async () => {
      TestBed.inject(PerfilService).guardarBorrador({
        editor: 999,
        indice: 0,
        titulo: 'Experiencia',
        original: '- Acme',
        markdown: '- Acme y Globex',
      });
      await pulsar(botonEditar(1));
      const ir = [
        ...elemento.querySelectorAll<HTMLButtonElement>('app-editor-seccion button'),
      ].find((b) => b.textContent?.trim() === 'Ir a «Experiencia»')!;
      await pulsar(ir);

      const secciones = elemento.querySelectorAll('app-seccion-plegable');
      expect(secciones[0].querySelector('textarea')?.value).toBe('- Acme y Globex');
      expect(elemento.querySelectorAll('app-editor-seccion')).toHaveLength(1);
      expect(avisos.exito).not.toHaveBeenCalled();
    });

    it('si la sección desaparece sin cambios, el editor se cierra, lo dice y el foco no se pierde', async () => {
      await pulsar(botonEditar(1));
      await releer([EDITABLE.secciones[0]]);

      expect(avisos.exito).toHaveBeenCalledWith(
        '«Filtros de búsqueda (confirmados)» ya no está en el perfil; he cerrado el editor.',
      );

      expect(elemento.querySelector('app-editor-seccion')).toBeNull();
      expect(document.activeElement).toBe(elemento.querySelector('h1'));
    });

    it('al cancelar, el foco no va a un aviso de un guardado anterior', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());
      guardado(1).flush({ ...EDITABLE, aviso: 'Otro programa lo ha cambiado justo después.' });
      await fixture.whenStable();

      await pulsar(botonEditar(0));
      [...elemento.querySelectorAll<HTMLButtonElement>('app-editor-seccion button')]
        .find((b) => b.textContent?.trim() === 'Cancelar')!
        .click();
      await fixture.whenStable();

      expect(document.activeElement).toBe(botonEditar(0));
    });

    it('si la sección ya no está, el editor se queda con lo escrito y su aviso', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      fixture.componentInstance['perfilService'].cargar();
      http
        .expectOne('/api/perfil')
        .flush(crearPerfil({ ...EDITABLE, hash: 'hash-2', secciones: [EDITABLE.secciones[0]] }));
      await fixture.whenStable();

      expect(elemento.querySelector('textarea')?.value).toBe('- Híbrido');
      expect(elemento.querySelector('app-editor-seccion div[role="alert"]')?.textContent).toContain(
        'esta sección ya no está en el mismo sitio',
      );

      // Al cancelar (descartando), el foco no se pierde: va al título
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
      [...elemento.querySelectorAll<HTMLButtonElement>('app-editor-seccion button')]
        .find((b) => b.textContent?.trim() === 'Cancelar')!
        .click();
      await fixture.whenStable();
      expect(elemento.querySelector('app-editor-seccion')).toBeNull();
      expect(document.activeElement).toBe(elemento.querySelector('h1'));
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
          detail: 'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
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
        'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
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

      botonEditar(0).focus();
      expect(await puedeSalir()).toBe(false);
      expect(abrirDialogo).toHaveBeenCalledTimes(1);
      expect(abrirDialogo.mock.lastCall![1].data).toEqual({
        titulo: '¿Salir sin guardar?',
        mensaje: 'Lo que has cambiado en «Filtros de búsqueda (confirmados)» se perderá.',
        confirmar: 'Descartar cambios',
        cancelar: 'Seguir editando',
      });
      // Al quedarse, se vuelve a escribir donde se estaba
      expect(document.activeElement).toBe(elemento.querySelector('textarea'));

      const cierre = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(cierre);
      expect(cierre.defaultPrevented).toBe(true);

      // Si sale aceptando perderlo, no queda borrador que recuperar
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
      expect(await puedeSalir()).toBe(true);
      expect(TestBed.inject(PerfilService).borrador()).toBeNull();
    });

    it('sin cambios, cerrar la pestaña no pregunta', async () => {
      await pulsar(botonEditar(1));

      const cierre = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(cierre);

      expect(cierre.defaultPrevented).toBe(false);
    });

    it('mientras guarda, salir pregunta (si el guardado falla, se perdería)', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());

      expect(await puedeSalir()).toBe(false);
      guardado(1).flush(crearPerfil({ ...EDITABLE, hash: 'hash-2' }));
    });

    it('si el guardado falla tras salir, al volver y editar esa sección se recupera lo escrito', async () => {
      await pulsar(botonEditar(1));
      await escribir('- Híbrido');
      await pulsar(botonGuardar());
      fixture.destroy();
      guardado(1).flush(
        {
          detail:
            'El equipo /empleo está usando tu perfil ahora mismo. Espera a que termine (suele tardar unos minutos) y pulsa «Guardar» otra vez. No cierres esta página o perderás lo escrito.',
          codigo: 'PerfilOcupado',
        },
        { status: 409, statusText: 'Conflict' },
      );

      fixture = TestBed.createComponent(PerfilPageComponent);
      elemento.remove();
      elemento = fixture.nativeElement as HTMLElement;
      document.body.appendChild(elemento);
      await fixture.whenStable();
      http.expectOne('/api/perfil').flush(EDITABLE);
      await fixture.whenStable();
      // Lo de los agentes ya se sabe de la primera visita: solo vuelve a pedir la última tanda
      http
        .expectOne('/api/perfil/propuestas')
        .flush(null, { status: 204, statusText: 'No Content' });
      await pulsar(botonEditar(1));

      expect(elemento.querySelector('textarea')?.value).toBe('- Híbrido');
    });
  });

  it('desde el PC, si el archivo no se puede guardar, lo dice una vez y no ofrece «Editar»', async () => {
    const motivo =
      'El perfil es demasiado largo (más de 60.000 caracteres) para editarlo aquí. Pide al equipo /empleo que lo acorte.';
    const elemento = await abrir();
    http.expectOne('/api/perfil').flush(
      crearPerfil({
        ...PERFIL,
        editable: true,
        demasiadoLargo: true,
        noGuardable: motivo,
        motivoNoEditable: motivo,
      }),
    );
    await fixture.whenStable();

    expect(textoDeLaTarjeta(elemento)).toBe(motivo);
    expect(elemento.querySelectorAll('button')).toHaveLength(0);
  });

  it('desde el móvil dice por qué solo se puede leer, con el texto de la API', async () => {
    const motivo =
      'Desde el móvil solo se puede leer. Para cambiarlo, abre la app en el ordenador.';
    const elemento = await abrir();
    http.expectOne('/api/perfil').flush(crearPerfil({ ...PERFIL, motivoNoEditable: motivo }));
    await fixture.whenStable();

    expect(textoDeLaTarjeta(elemento)).toBe(motivo);
    expect(elemento.textContent).not.toContain('Aquí solo se lee');
    expect(elemento.querySelectorAll('button')).toHaveLength(0);
    // Ni «Mejorar el perfil con Claude»: ni siquiera pregunta si hay agentes
    expect(elemento.querySelector('app-mejorar-perfil')).toBeNull();
    http.expectNone('/api/sistema/info');
    http.expectNone('/api/perfil/propuestas');
  });

  it('en la demo enseña las propuestas de Claude sin botones para guardarlas ni descartarlas', async () => {
    const motivo = 'En la demo el perfil solo se puede leer.';
    const elemento = await abrir();
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ modo: 'Demo' }));
    http.expectOne('/api/perfil').flush(crearPerfil({ ...PERFIL, motivoNoEditable: motivo }));
    await fixture.whenStable();
    http.expectOne('/api/perfil/propuestas').flush(
      crearPropuestas({
        propuestas: [crearPropuesta({ id: 1 })],
        aplicables: false,
        motivoNoAplicables: motivo,
      }),
    );
    await fixture.whenStable();

    expect(elemento.querySelectorAll('app-propuesta-perfil')).toHaveLength(1);
    expect(elemento.textContent).toContain('Claude propuso 1 cambio');
    expect(elemento.querySelectorAll('button, input[type=checkbox]')).toHaveLength(0);
  });

  describe('propuestas de Claude', () => {
    const EDITABLE = crearPerfil({ ...PERFIL, editable: true, hash: 'hash-1' });
    const TANDA = crearPropuestas({
      propuestas: [crearPropuesta({ id: 1, seccion: 'Experiencia', antes: '- Acme' })],
    });
    let elemento: HTMLElement;

    beforeEach(async () => {
      elemento = await abrir();
      document.body.appendChild(elemento);
      http.expectOne('/api/perfil').flush(EDITABLE);
      await fixture.whenStable();
      responderMejorar(TANDA);
      await fixture.whenStable();
    });

    afterEach(() => elemento.remove());

    const guardar = () =>
      [...elemento.querySelectorAll('button')].find((b) =>
        b.textContent?.includes('cambio en el perfil'),
      )!;

    it('con una sección en el editor no deja guardar las propuestas', async () => {
      elemento.querySelector<HTMLInputElement>('app-mejorar-perfil input[type=checkbox]')!.click();
      elemento.querySelector<HTMLButtonElement>('#editar-seccion-1')!.click();
      await fixture.whenStable();

      expect(guardar().getAttribute('aria-disabled')).toBe('true');
      expect(elemento.querySelector('#revision-propuestas-pista')?.textContent?.trim()).toBe(
        'Antes guarda o cancela «Filtros de búsqueda (confirmados)».',
      );
    });

    it('tras guardarlas abre la sección cambiada, y el editor ya parte del texto nuevo', async () => {
      const experiencia = elemento.querySelectorAll('details')[0];
      expect(experiencia.open).toBe(false);
      elemento.querySelector<HTMLInputElement>('app-mejorar-perfil input[type=checkbox]')!.click();
      await fixture.whenStable();
      guardar().click();
      http.expectOne('/api/perfil/propuestas/7/aplicar').flush({
        ...EDITABLE,
        hash: 'hash-2',
        secciones: [
          { titulo: 'Experiencia', markdown: '- Acme, con Angular' },
          PERFIL.secciones[1],
        ],
      });
      await fixture.whenStable();

      expect(experiencia.open).toBe(true);
      elemento.querySelector<HTMLButtonElement>('#editar-seccion-0')!.click();
      await fixture.whenStable();
      expect(elemento.querySelector('textarea')?.value).toBe('- Acme, con Angular');
    });
  });

  it('al guardar propuestas abre su sección aunque estuviera abierta y se plegara a mano', async () => {
    const elemento = await abrir();
    const editable = crearPerfil({ ...PERFIL, editable: true, hash: 'hash-1' });
    http.expectOne('/api/perfil').flush(editable);
    await fixture.whenStable();
    responderMejorar(
      crearPropuestas({
        propuestas: [crearPropuesta({ seccion: 'Filtros de búsqueda (confirmados)' })],
      }),
    );
    await fixture.whenStable();
    const filtros = elemento.querySelectorAll('details')[1];
    // Los filtros empiezan abiertos ([open] ya vale true): plegarla a mano no cambia la entrada
    expect(filtros.open).toBe(true);
    filtros.open = false;

    elemento.querySelector<HTMLInputElement>('app-mejorar-perfil input[type=checkbox]')!.click();
    await fixture.whenStable();
    [...elemento.querySelectorAll('button')]
      .find((b) => b.textContent?.includes('cambio en el perfil'))!
      .click();
    http.expectOne('/api/perfil/propuestas/7/aplicar').flush({ ...editable, hash: 'hash-2' });
    await fixture.whenStable();

    expect(filtros.open).toBe(true);
  });

  it('sin motivo y sin poder editar, se queda el texto de siempre', async () => {
    const elemento = await abrir();
    http.expectOne('/api/perfil').flush(crearPerfil({ ...PERFIL, motivoNoEditable: null }));
    await fixture.whenStable();

    expect(textoDeLaTarjeta(elemento)).toBe(
      'Aquí solo se lee. Para cambiarlo, díselo al equipo /empleo. Desde el PC puedes pedir a Claude que lo mejore.',
    );
  });

  describe('respuestas habituales', () => {
    const SECCIONES = [
      ...PERFIL.secciones,
      {
        titulo: 'Respuestas habituales de formularios',
        markdown: '- **Disponibilidad**: Inmediata',
      },
    ];
    const LISTA = {
      indice: 2,
      respuestas: [{ pregunta: 'Disponibilidad', respuesta: 'Inmediata' }],
      motivoSoloTexto: null,
    };

    async function abrirCon(cambios: Partial<Perfil>): Promise<HTMLElement> {
      const elemento = await abrir();
      http.expectOne('/api/perfil').flush(crearPerfil({ ...PERFIL, editable: true, ...cambios }));
      await fixture.whenStable();
      responderMejorar();
      await fixture.whenStable();
      return elemento;
    }

    function respuestas(elemento: HTMLElement): HTMLElement | null {
      return elemento.querySelectorAll('details')[2]?.querySelector('app-respuestas-habituales');
    }

    it('su sección se edita como lista: sin «Editar» ni su texto', async () => {
      const elemento = await abrirCon({ secciones: SECCIONES, respuestasHabituales: LISTA });

      expect(elemento.querySelectorAll('details')).toHaveLength(3);
      expect(elemento.querySelector('#editar-seccion-2')).toBeNull();
      expect(elemento.querySelector('#editar-seccion-1')).not.toBeNull();
      expect(respuestas(elemento)?.querySelector('li')?.textContent).toContain('Inmediata');
      expect(
        elemento.querySelectorAll('details')[2].querySelector('app-texto-markdown'),
      ).toBeNull();
    });

    it('si tiene otras líneas, se edita como texto y dice por qué', async () => {
      const elemento = await abrirCon({
        secciones: SECCIONES,
        respuestasHabituales: { ...LISTA, motivoSoloTexto: 'Edítala como texto.' },
      });

      expect(elemento.querySelector('#editar-seccion-2')).not.toBeNull();
      expect(respuestas(elemento)?.textContent).toContain('Edítala como texto.');
      expect(respuestas(elemento)?.querySelector('li')).toBeNull();
    });

    it('si aún no existe, desde el PC sale al final para añadir la primera', async () => {
      const elemento = await abrirCon({});

      const ultima = elemento.querySelectorAll('details')[2];
      expect(ultima.querySelector('summary')?.textContent).toContain(
        'Respuestas habituales de formularios',
      );
      expect(ultima.textContent).toContain('Todavía no tienes respuestas habituales.');
      expect(ultima.querySelector('#anadir-respuesta')).not.toBeNull();
    });

    it('si tras un 409 la sección cambia de sitio, la lista sin guardar sigue y salir pregunta', async () => {
      const elemento = await abrirCon({ secciones: SECCIONES, respuestasHabituales: LISTA });
      elemento.querySelector<HTMLButtonElement>('[aria-label="Borrar «Disponibilidad»"]')!.click();
      await fixture.whenStable();
      [...elemento.querySelectorAll<HTMLButtonElement>('app-respuestas-habituales button')]
        .find((b) => b.textContent?.trim() === 'Guardar')!
        .click();
      http
        .expectOne('/api/perfil/respuestas-habituales')
        .flush(
          { detail: 'El perfil ha cambiado.', codigo: 'PerfilCambiado' },
          { status: 409, statusText: 'Conflict' },
        );
      http.expectOne('/api/perfil').flush(
        crearPerfil({
          ...PERFIL,
          editable: true,
          hash: 'hash-2',
          secciones: [SECCIONES[2], ...PERFIL.secciones],
          respuestasHabituales: { ...LISTA, indice: 0 },
        }),
      );
      await fixture.whenStable();

      const primera = elemento.querySelectorAll('details')[0];
      expect(primera.querySelector('app-respuestas-habituales li')).toBeNull();
      expect(primera.textContent).toContain('Todavía no tienes respuestas habituales.');
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
      const salir = fixture.componentInstance.puedeSalir();
      expect(isObservable(salir) ? await firstValueFrom(salir) : salir).toBe(true);
      expect(abrirDialogo).toHaveBeenCalled();
      expect(TestBed.inject(PerfilService).borradorRespuestas()).toBeNull();
    });

    it('al guardar la primera, abre su sección nueva y lleva el foco a su «Añadir»', async () => {
      const elemento = await abrirCon({});
      document.body.appendChild(elemento);
      elemento.querySelector<HTMLButtonElement>('#anadir-respuesta')!.click();
      await fixture.whenStable();
      const escribir = (id: string, texto: string): void => {
        const campo = elemento.querySelector<HTMLInputElement>(`#${id}`)!;
        campo.value = texto;
        campo.dispatchEvent(new Event('input'));
      };
      escribir('pregunta-habitual', 'Disponibilidad');
      escribir('respuesta-habitual', 'Inmediata');
      elemento
        .querySelector<HTMLButtonElement>('app-respuestas-habituales [type="submit"]')!
        .click();
      await fixture.whenStable();
      const guardar = [
        ...elemento.querySelectorAll<HTMLButtonElement>('app-respuestas-habituales button'),
      ].find((b) => b.textContent?.trim() === 'Guardar')!;
      guardar.focus();
      guardar.click();
      http.expectOne('/api/perfil/respuestas-habituales').flush(
        crearPerfil({
          ...PERFIL,
          editable: true,
          hash: 'hash-2',
          secciones: SECCIONES,
          respuestasHabituales: LISTA,
        }),
      );
      await fixture.whenStable();

      const nueva = elemento.querySelectorAll('details')[2];
      expect(elemento.querySelectorAll('details')).toHaveLength(3);
      expect(nueva.open).toBe(true);
      expect(nueva.querySelector('li')?.textContent).toContain('Inmediata');
      expect(document.activeElement).toBe(nueva.querySelector('#anadir-respuesta'));
      elemento.remove();
    });

    it('con cambios sin guardar en ellas, salir de la página y cerrar la pestaña preguntan', async () => {
      const elemento = await abrirCon({ secciones: SECCIONES, respuestasHabituales: LISTA });
      document.body.appendChild(elemento);
      elemento.querySelector<HTMLButtonElement>('[aria-label="Borrar «Disponibilidad»"]')!.click();
      await fixture.whenStable();

      const salir = fixture.componentInstance.puedeSalir();
      expect(isObservable(salir) ? await firstValueFrom(salir) : salir).toBe(false);
      expect(abrirDialogo.mock.lastCall![1].data.mensaje).toBe(
        'Lo que has cambiado en tus respuestas habituales se perderá.',
      );
      // Al quedarse, el foco vuelve a sus respuestas y no al enlace pulsado
      await fixture.whenStable();
      expect(document.activeElement?.id).toBe('guardar-respuestas');
      const cierre = new Event('beforeunload', { cancelable: true });
      window.dispatchEvent(cierre);
      expect(cierre.defaultPrevented).toBe(true);
      elemento.remove();
    });
  });

  /** El texto del recuadro de la tarjeta que dice si se puede editar */
  function textoDeLaTarjeta(elemento: HTMLElement): string | undefined {
    return elemento.querySelector('p.rounded-md > span')?.textContent?.trim();
  }
});
