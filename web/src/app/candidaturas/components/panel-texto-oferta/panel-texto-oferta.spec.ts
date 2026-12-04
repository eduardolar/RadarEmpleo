import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, inject } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AvisosService } from '../../../shared/services/avisos.service';
import { CandidaturaDetalle } from '../../interfaces/candidatura.interface';
import { CandidaturasService } from '../../services/candidaturas.service';
import { crearDetalle } from '../../utils/candidatura-de-prueba';
import { PanelTextoOferta } from './panel-texto-oferta';

// Como en la ficha: el panel recibe la ficha del servicio, y así se ve cómo la deja al día al guardar
@Component({
  imports: [PanelTextoOferta],
  template: `@if (servicio.detalle(); as c) {
    <app-panel-texto-oferta [candidatura]="c" />
  }`,
})
class Anfitrion {
  protected readonly servicio = inject(CandidaturasService);
}

const LEIDA = '2026-10-27T08:00:00Z';
const NUEVA = '2026-10-28T09:00:00Z';
const URL_TEXTO = '/api/candidaturas/1/texto-oferta';

describe('PanelTextoOferta', () => {
  let fixture: ComponentFixture<Anfitrion>;
  let http: HttpTestingController;
  let avisos: {
    exito: ReturnType<typeof vi.fn>;
    error: ReturnType<typeof vi.fn>;
  };

  async function crear(cambios: Partial<CandidaturaDetalle> = {}): Promise<void> {
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [Anfitrion],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(CandidaturasService).cargarDetalle(1);
    http
      .expectOne('/api/candidaturas/1')
      .flush(crearDetalle({ id: 1, fechaUltimoCambio: LEIDA, ...cambios }));
    fixture = TestBed.createComponent(Anfitrion);
    // Conectado al documento para comprobar el foco
    document.body.appendChild(fixture.nativeElement);
    await fixture.whenStable();
  }

  afterEach(() => {
    http.verify();
    (fixture.nativeElement as HTMLElement).remove();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function campo(): HTMLTextAreaElement | null {
    return elemento().querySelector('textarea');
  }

  function boton(texto: string): HTMLButtonElement | undefined {
    return [...elemento().querySelectorAll('button')].find((b) => b.textContent?.trim() === texto);
  }

  async function pulsar(texto: string): Promise<void> {
    boton(texto)!.click();
    await fixture.whenStable();
  }

  async function escribir(valor: string): Promise<void> {
    campo()!.value = valor;
    campo()!.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  function errorDelCampo(): string {
    return elemento().querySelector('mat-error')?.textContent?.trim() ?? '';
  }

  /** Guarda lo escrito y responde la API con un error */
  async function guardarConError(estado: number, cuerpo: object = {}): Promise<void> {
    await pulsar('Guardar');
    http.expectOne(URL_TEXTO).flush(cuerpo, { status: estado, statusText: 'Error' });
    await fixture.whenStable();
  }

  describe('sin texto', () => {
    it('explica para qué sirve y ofrece un campo con su etiqueta para pegarlo', async () => {
      await crear();

      expect(elemento().textContent).toContain(
        'Si la app no puede leer la oferta, por ejemplo en LinkedIn, pega aquí su texto.',
      );
      expect(elemento().querySelector('mat-label')?.textContent).toContain('Texto de la oferta');
      expect(campo()!.getAttribute('aria-describedby')).toContain('ayuda-texto-oferta');
      expect(boton('Editar')).toBeUndefined();
      expect(boton('Quitar')).toBeUndefined();
    });

    it('guarda con la versión leída, deja la ficha con la respuesta y lleva el foco al título', async () => {
      await crear();
      await escribir('Buscamos Angular');

      await pulsar('Guardar');
      const peticion = http.expectOne(URL_TEXTO);
      expect(peticion.request.method).toBe('PUT');
      expect(peticion.request.body).toEqual({
        textoOferta: 'Buscamos Angular',
        fechaUltimoCambioLeida: LEIDA,
      });
      peticion.flush(
        crearDetalle({ id: 1, textoOferta: 'Buscamos Angular', fechaUltimoCambio: NUEVA }),
      );
      await fixture.whenStable();

      // La versión nueva es la que mandará el siguiente guardado (también el de «Editar»)
      expect(TestBed.inject(CandidaturasService).detalle()?.fechaUltimoCambio).toBe(NUEVA);
      expect(avisos.exito).toHaveBeenCalledWith('Texto de la oferta guardado.');
      expect(campo()).toBeNull();
      expect(elemento().querySelector('#texto-oferta-guardado')?.textContent).toContain(
        'Buscamos Angular',
      );
      expect(document.activeElement).toBe(elemento().querySelector('h2'));
    });

    it('vacío no se guarda: lo dice junto al campo', async () => {
      await crear();

      await pulsar('Guardar');

      expect(errorDelCampo()).toBe('Pega el texto de la oferta antes de guardar.');
      expect(document.activeElement).toBe(campo());
    });
  });

  describe('con texto', () => {
    it('se ve con Editar y Quitar; Editar lo pone en el campo con el foco y Cancelar vuelve', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      expect(campo()).toBeNull();
      await pulsar('Editar');

      expect(campo()!.value).toBe('Buscamos Angular');
      expect(document.activeElement).toBe(campo());

      await escribir('Otra cosa');
      await pulsar('Cancelar');

      expect(campo()).toBeNull();
      expect(elemento().textContent).toContain('Buscamos Angular');
      expect(document.activeElement).toBe(boton('Editar'));
    });

    it('Quitar lo borra en la API y vuelve a ofrecer el campo vacío', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      await pulsar('Quitar');
      const peticion = http.expectOne(URL_TEXTO);
      expect(peticion.request.body).toEqual({ textoOferta: null, fechaUltimoCambioLeida: LEIDA });
      peticion.flush(crearDetalle({ id: 1, textoOferta: null, fechaUltimoCambio: NUEVA }));
      await fixture.whenStable();

      expect(avisos.exito).toHaveBeenCalledWith('Texto de la oferta quitado.');
      expect(campo()!.value).toBe('');
      expect(errorDelCampo()).toBe('');
      expect(document.activeElement).toBe(elemento().querySelector('h2'));
    });

    it('si es largo, sale plegado con «Ver todo» y se despliega', async () => {
      await crear({ textoOferta: 'Línea\n'.repeat(10) + 'Final' });
      const texto = elemento().querySelector('#texto-oferta-guardado')!;

      expect(texto.classList).toContain('line-clamp-6');
      const verTodo = boton('Ver todo')!;
      expect(verTodo.getAttribute('aria-expanded')).toBe('false');
      expect(verTodo.getAttribute('aria-controls')).toBe('texto-oferta-guardado');

      await pulsar('Ver todo');

      expect(texto.classList).not.toContain('line-clamp-6');
      expect(boton('Ver menos')!.getAttribute('aria-expanded')).toBe('true');
    });

    it('si es corto, se ve entero y sin «Ver todo»', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      expect(elemento().querySelector('#texto-oferta-guardado')!.classList).not.toContain(
        'line-clamp-6',
      );
      expect(boton('Ver todo')).toBeUndefined();
    });
  });

  describe('errores', () => {
    it('el 400 sale junto al campo con el texto de la API y lo describe', async () => {
      const mensaje =
        'El texto pegado es demasiado largo: pega solo el de la oferta (máximo 20 000 caracteres).';
      await crear();
      await escribir('Muy largo');

      await guardarConError(400, { errors: { textoOferta: [mensaje] } });

      expect(errorDelCampo()).toBe(mensaje);
      const idError = elemento().querySelector('mat-error')!.id;
      expect(campo()!.getAttribute('aria-describedby')).toContain(idError);
      expect(document.activeElement).toBe(campo());
      expect(avisos.error).not.toHaveBeenCalled();
    });

    it('el 413 dice claro que es demasiado grande', async () => {
      await crear();
      await escribir('Enorme');

      await guardarConError(413);

      expect(errorDelCampo()).toBe(
        'El texto es demasiado grande para enviarlo: pega solo el de la oferta (máximo 20 000 caracteres).',
      );
    });

    it('el 409 avisa con «Recargar la ficha», no deja guardar y conserva lo pegado', async () => {
      await crear();
      await escribir('Buscamos Angular');

      await guardarConError(409, { detail: 'Ha cambiado.' });

      const aviso = elemento().querySelector('[role="alert"]')!;
      expect(aviso.textContent).toContain(
        'Esta candidatura ha cambiado desde que abriste la ficha',
      );
      expect(document.activeElement).toBe(aviso);
      expect(boton('Guardar')!.getAttribute('aria-disabled')).toBe('true');

      // Desactivado con disabledInteractive: el clic llega, pero no manda nada
      await pulsar('Guardar');
      http.expectNone(URL_TEXTO);

      await pulsar('Recargar la ficha');
      expect(document.activeElement).toBe(campo());
      http
        .expectOne('/api/candidaturas/1')
        .flush(crearDetalle({ id: 1, fechaUltimoCambio: NUEVA }));
      await fixture.whenStable();

      expect(elemento().querySelector('[role="alert"]')).toBeNull();
      expect(campo()!.value).toBe('Buscamos Angular');
      await pulsar('Guardar');
      expect(http.expectOne(URL_TEXTO).request.body).toEqual({
        textoOferta: 'Buscamos Angular',
        fechaUltimoCambioLeida: NUEVA,
      });
    });

    it('al quitar, un error va al aviso (no hay campo a la vista)', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      await pulsar('Quitar');
      http.expectOne(URL_TEXTO).flush({ detail: 'Falló.' }, { status: 500, statusText: 'Error' });

      expect(avisos.error).toHaveBeenCalled();
    });
  });

  describe('contador', () => {
    it('no sale con un texto corriente', async () => {
      await crear();
      await escribir('a'.repeat(5000));

      expect(elemento().querySelector('mat-hint')).toBeNull();
    });

    it('cuando falta poco sale «N de 20 000» y describe el campo', async () => {
      await crear();
      await escribir('a'.repeat(18500));

      const hint = elemento().querySelector('mat-hint')!;
      expect(hint.textContent?.trim()).toBe('18 500 de 20 000');
      expect(hint.classList).not.toContain('text-error');
      expect(campo()!.getAttribute('aria-describedby')).toContain(hint.id);
    });

    it('pasado el máximo, se marca en rojo', async () => {
      await crear();
      await escribir('a'.repeat(20001));

      const hint = elemento().querySelector('mat-hint')!;
      expect(hint.textContent?.trim()).toBe('20 001 de 20 000');
      expect(hint.classList).toContain('text-error');
    });
  });
});
