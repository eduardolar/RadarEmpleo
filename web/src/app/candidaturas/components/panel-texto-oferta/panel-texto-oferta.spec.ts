import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, inject, signal } from '@angular/core';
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
    <app-panel-texto-oferta
      [candidatura]="c"
      [fueraDelProceso]="fueraDelProceso()"
      (guardado)="guardados = guardados + 1"
    />
  }`,
})
class Anfitrion {
  protected readonly servicio = inject(CandidaturasService);
  readonly fueraDelProceso = signal(false);
  guardados = 0;
}

const LEIDA = '2026-10-27T08:00:00Z';
const NUEVA = '2026-10-28T09:00:00Z';
const URL_TEXTO = '/api/candidaturas/1/texto-oferta';
const LARGO =
  'El texto es demasiado largo: pega solo el anuncio, sin el resto de la página (máximo 20 000 caracteres).';
const CAMBIADA =
  'Esta candidatura ha cambiado mientras la tenías abierta (en otra pestaña o con un análisis de Claude).';
const ERROR_500 = 'Ha ocurrido un error inesperado (código 500). Vuelve a probar en un momento.';

describe('PanelTextoOferta', () => {
  let fixture: ComponentFixture<Anfitrion>;
  let http: HttpTestingController;
  let avisos: Record<'exito' | 'error' | 'deshacible', ReturnType<typeof vi.fn>>;

  async function crear(cambios: Partial<CandidaturaDetalle> = {}): Promise<void> {
    avisos = { exito: vi.fn(), error: vi.fn(), deshacible: vi.fn() };
    TestBed.configureTestingModule({
      imports: [Anfitrion],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    servicio().cargarDetalle(1);
    responderFicha({ fechaUltimoCambio: LEIDA, ...cambios });
    fixture = TestBed.createComponent(Anfitrion);
    // Conectado al documento para comprobar el foco
    document.body.appendChild(fixture.nativeElement);
    await fixture.whenStable();
  }

  afterEach(() => {
    http.verify();
    (fixture.nativeElement as HTMLElement).remove();
  });

  function servicio(): CandidaturasService {
    return TestBed.inject(CandidaturasService);
  }

  function responderFicha(cambios: Partial<CandidaturaDetalle>): void {
    http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, ...cambios }));
  }

  /** Vuelve a leer la ficha (otra pestaña, un análisis) y responde con estos datos */
  async function recargarCon(cambios: Partial<CandidaturaDetalle>): Promise<void> {
    servicio().cargarDetalle(1);
    responderFicha(cambios);
    await fixture.whenStable();
  }

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function campo(): HTMLTextAreaElement | null {
    return elemento().querySelector('textarea');
  }

  function titulo(): HTMLElement | null {
    return elemento().querySelector('h2');
  }

  function aviso(): HTMLElement | null {
    return elemento().querySelector('[role="alert"]');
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

  async function pegar(valor: string): Promise<void> {
    await pulsar('Pegar el texto de la oferta');
    await escribir(valor);
  }

  function errorDelCampo(): string {
    return elemento().querySelector('mat-error')?.textContent?.trim() ?? '';
  }

  async function responder(estado: number, cuerpo: object = {}): Promise<void> {
    http.expectOne(URL_TEXTO).flush(cuerpo, { status: estado, statusText: 'Error' });
    await fixture.whenStable();
  }

  describe('sin texto', () => {
    it('sale plegado: la ayuda, «Abrir la oferta» y «Pegar el texto de la oferta», sin campo', async () => {
      await crear({ enlace: 'https://www.linkedin.com/jobs/view/1' });

      expect(elemento().querySelector('#ayuda-texto-oferta')?.textContent).toContain(
        '¿La app no puede abrir la oferta? Pasa a menudo con LinkedIn.',
      );
      expect(elemento().querySelector('a')?.getAttribute('href')).toBe(
        'https://www.linkedin.com/jobs/view/1',
      );
      expect(campo()).toBeNull();
      expect(boton('Pegar el texto de la oferta')!.hasAttribute('mat-stroked-button')).toBe(true);
    });

    it('sin enlace no ofrece abrirla', async () => {
      await crear();

      expect(elemento().querySelector('a')).toBeNull();
    });

    it('«Pegar» abre el campo con el foco y su etiqueta; Cancelar lo pliega y devuelve el foco', async () => {
      await crear();

      await pulsar('Pegar el texto de la oferta');

      expect(document.activeElement).toBe(campo());
      expect(campo()!.getAttribute('aria-describedby')).toContain('ayuda-texto-oferta');
      expect(campo()!.placeholder).toBe(
        'Pega aquí el texto del anuncio: puesto, requisitos, qué ofrecen…',
      );
      expect(elemento().querySelector('mat-label')?.textContent).toContain('Texto de la oferta');

      await pulsar('Cancelar');

      expect(campo()).toBeNull();
      expect(document.activeElement).toBe(boton('Pegar el texto de la oferta'));
    });

    it('guarda con la versión leída, deja la ficha con la respuesta, avisa a la ficha y enfoca el título', async () => {
      await crear();
      await pegar('Buscamos Angular');

      await pulsar('Guardar el texto');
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
      expect(servicio().detalle()?.fechaUltimoCambio).toBe(NUEVA);
      expect(fixture.componentInstance.guardados).toBe(1);
      // El aviso lo da la ficha, que sabe si se puede analizar
      expect(avisos.exito).not.toHaveBeenCalled();
      expect(campo()).toBeNull();
      expect(elemento().querySelector('#texto-oferta-guardado')?.textContent).toContain(
        'Buscamos Angular',
      );
      expect(document.activeElement).toBe(titulo());
    });

    it('un doble clic en «Guardar el texto» manda una sola petición', async () => {
      await crear();
      await pegar('Buscamos Angular');

      boton('Guardar el texto')!.click();
      boton('Guardar el texto')!.click();
      await fixture.whenStable();

      expect(boton('Guardando…')).toBeDefined();
      http.expectOne(URL_TEXTO).flush(crearDetalle({ id: 1, textoOferta: 'Buscamos Angular' }));
    });

    it('vacío no se guarda: lo dice junto al campo', async () => {
      await crear();
      await pulsar('Pegar el texto de la oferta');

      await pulsar('Guardar el texto');

      expect(errorDelCampo()).toBe('Pega el texto de la oferta antes de guardar.');
      expect(document.activeElement).toBe(campo());
    });

    it('descartada o cerrada, el bloque no sale; con texto, sí', async () => {
      await crear();
      fixture.componentInstance.fueraDelProceso.set(true);
      await fixture.whenStable();

      expect(titulo()).toBeNull();

      await recargarCon({ textoOferta: 'Buscamos Angular' });

      expect(titulo()).not.toBeNull();
    });
  });

  describe('con texto', () => {
    it('Editar lo pone en el campo con el foco; Cancelar vuelve con el foco en Editar', async () => {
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

    it('vaciarlo al editar explica cómo se borra', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });
      await pulsar('Editar');
      await escribir('   ');

      await pulsar('Guardar el texto');

      expect(errorDelCampo()).toBe(
        'El campo está vacío. Para borrar el texto, pulsa «Cancelar» y luego «Quitar».',
      );
    });

    it('si mientras tanto se ha quitado el texto guardado, vaciarlo da el mensaje normal', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });
      await pulsar('Editar');
      await escribir('');
      await recargarCon({ textoOferta: null });

      await pulsar('Guardar el texto');

      expect(errorDelCampo()).toBe('Pega el texto de la oferta antes de guardar.');
    });

    it('Quitar lo borra en la API, lo dice mientras y avisa con «Deshacer»', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      await pulsar('Quitar');
      expect(boton('Quitando…')!.getAttribute('aria-label')).toBe('Quitando el texto de la oferta');
      const peticion = http.expectOne(URL_TEXTO);
      expect(peticion.request.body).toEqual({ textoOferta: null, fechaUltimoCambioLeida: LEIDA });
      peticion.flush(crearDetalle({ id: 1, textoOferta: null, fechaUltimoCambio: NUEVA }));
      await fixture.whenStable();

      expect(avisos.deshacible).toHaveBeenCalledWith(
        'Texto de la oferta quitado.',
        expect.any(Function),
      );
      expect(boton('Pegar el texto de la oferta')).toBeDefined();
      expect(document.activeElement).toBe(titulo());
    });

    it('«Deshacer» vuelve a guardar el texto quitado con la versión que dejó el quitarlo', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });
      await pulsar('Quitar');
      http.expectOne(URL_TEXTO).flush(crearDetalle({ id: 1, fechaUltimoCambio: NUEVA }));
      await fixture.whenStable();

      const deshacer = avisos.deshacible.mock.calls[0][1] as () => boolean;
      expect(deshacer()).toBe(true);
      const peticion = http.expectOne(URL_TEXTO);
      expect(peticion.request.body).toEqual({
        textoOferta: 'Buscamos Angular',
        fechaUltimoCambioLeida: NUEVA,
      });
      peticion.flush(crearDetalle({ id: 1, textoOferta: 'Buscamos Angular' }));
      await fixture.whenStable();

      expect(avisos.exito).toHaveBeenCalledWith('Texto de la oferta recuperado.');
      expect(elemento().querySelector('#texto-oferta-guardado')?.textContent).toContain(
        'Buscamos Angular',
      );
    });

    it('si la candidatura ha cambiado después de quitarlo, «Deshacer» lo dice', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });
      await pulsar('Quitar');
      http.expectOne(URL_TEXTO).flush(crearDetalle({ id: 1, fechaUltimoCambio: NUEVA }));
      await fixture.whenStable();

      (avisos.deshacible.mock.calls[0][1] as () => boolean)();
      await responder(409, { detail: 'Ha cambiado.' });

      expect(avisos.error).toHaveBeenCalledWith(
        'No se ha podido deshacer: la candidatura ha cambiado después de quitarlo.',
      );
    });

    it('descartada, tras quitarlo el bloque sigue (para deshacer o volver a pegarlo)', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });
      fixture.componentInstance.fueraDelProceso.set(true);
      await pulsar('Quitar');
      http.expectOne(URL_TEXTO).flush(crearDetalle({ id: 1 }));
      await fixture.whenStable();

      expect(titulo()).not.toBeNull();
      expect(document.activeElement).toBe(titulo());
    });

    it('si es largo, sale plegado a 6 líneas (el relleno fuera del recorte) y se despliega', async () => {
      await crear({ textoOferta: 'Línea\n'.repeat(10) + 'Final' });
      const texto = elemento().querySelector('#texto-oferta-guardado')!;

      expect(texto.classList).toContain('line-clamp-6');
      expect(texto.className).not.toMatch(/\bp-\d/);
      expect(texto.parentElement!.classList).toContain('p-3');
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

  describe('lo escrito no se pierde', () => {
    it('si la ficha se vuelve a leer con la misma candidatura, el campo sigue con lo escrito', async () => {
      await crear();
      await pegar('Buscamos Angular');

      await recargarCon({ encaje: 'Medio' });

      expect(campo()!.value).toBe('Buscamos Angular');
    });

    it('si llega otro texto guardado, el campo sigue abierto y avisa de que lo reemplaza', async () => {
      await crear();
      await pegar('El mío');

      await recargarCon({ textoOferta: 'El de la otra pestaña' });

      expect(campo()!.value).toBe('El mío');
      const estado = elemento().querySelector('[role="status"]')!;
      expect(estado.textContent).toContain(
        'Mientras tanto se ha guardado otro texto. Si guardas el tuyo, lo reemplaza.',
      );
      expect(estado.textContent).not.toContain('El de la otra pestaña');

      await pulsar('Ver el guardado');

      expect(estado.textContent).toContain('El de la otra pestaña');
      expect(boton('Ocultar el guardado')!.getAttribute('aria-expanded')).toBe('true');
    });
  });

  describe('errores', () => {
    it('el 400 sale junto al campo con el texto de la API y lo describe', async () => {
      await crear();
      await pegar('Muy largo');

      await pulsar('Guardar el texto');
      await responder(400, { errors: { textoOferta: [LARGO] } });

      expect(errorDelCampo()).toBe(LARGO);
      const idError = elemento().querySelector('mat-error')!.id;
      expect(campo()!.getAttribute('aria-describedby')).toContain(idError);
      expect(document.activeElement).toBe(campo());
      expect(avisos.error).not.toHaveBeenCalled();
    });

    it('un 400 de otro campo va al aviso', async () => {
      await crear();
      await pegar('Texto');

      await pulsar('Guardar el texto');
      await responder(400, {
        detail: 'Falta la versión.',
        errors: { fechaUltimoCambioLeida: ['Falta la versión.'] },
      });

      expect(avisos.error).toHaveBeenCalledWith('Falta la versión.');
      expect(errorDelCampo()).toBe('');
    });

    it('el 413 sale junto al campo, sin aviso, con el foco en el campo', async () => {
      await crear();
      await pegar('Enorme');

      await pulsar('Guardar el texto');
      await responder(413);

      expect(errorDelCampo()).toBe(LARGO);
      expect(avisos.error).not.toHaveBeenCalled();
      expect(document.activeElement).toBe(campo());
    });

    it('un 500 va al aviso con su mensaje y conserva lo escrito', async () => {
      await crear();
      await pegar('Texto');

      await pulsar('Guardar el texto');
      await responder(500);

      expect(avisos.error).toHaveBeenCalledWith(ERROR_500);
      expect(campo()!.value).toBe('Texto');
    });

    it('el 409 al guardar avisa con «Recargar la ficha», no deja guardar y conserva lo pegado', async () => {
      await crear();
      await pegar('Buscamos Angular');

      await pulsar('Guardar el texto');
      await responder(409, { detail: 'Ha cambiado.' });

      expect(aviso()!.textContent).toContain(CAMBIADA);
      expect(aviso()!.textContent).toContain(
        'Recarga la ficha y vuelve a pulsar «Guardar el texto»: lo que has pegado no se pierde.',
      );
      expect(document.activeElement).toBe(aviso());
      expect(boton('Guardar el texto')!.getAttribute('aria-disabled')).toBe('true');

      // Desactivado con disabledInteractive: el clic llega, pero no manda nada
      await pulsar('Guardar el texto');
      http.expectNone(URL_TEXTO);

      await pulsar('Recargar la ficha');
      expect(document.activeElement).toBe(campo());
      responderFicha({ fechaUltimoCambio: NUEVA });
      await fixture.whenStable();

      expect(aviso()).toBeNull();
      expect(campo()!.value).toBe('Buscamos Angular');
      await pulsar('Guardar el texto');
      expect(http.expectOne(URL_TEXTO).request.body).toEqual({
        textoOferta: 'Buscamos Angular',
        fechaUltimoCambioLeida: NUEVA,
      });
    });

    it('si tras el 409 al guardar se cancela, el aviso que pide volver a guardar se va', async () => {
      await crear();
      await pegar('Buscamos Angular');
      await pulsar('Guardar el texto');
      await responder(409, { detail: 'Ha cambiado.' });
      expect(aviso()).not.toBeNull();

      await pulsar('Cancelar');

      expect(aviso()).toBeNull();
      expect(campo()).toBeNull();
      expect(document.activeElement).toBe(boton('Pegar el texto de la oferta'));
    });

    it('si la ficha ya se ha vuelto a leer cuando llega el 409, no deja un aviso fijo: pide repetir', async () => {
      await crear();
      await pegar('Buscamos Angular');
      await pulsar('Guardar el texto');

      await recargarCon({ fechaUltimoCambio: NUEVA });
      await responder(409, { detail: 'Ha cambiado.' });

      expect(aviso()).toBeNull();
      expect(avisos.error).toHaveBeenCalledWith(
        'No se ha guardado: la candidatura acababa de cambiar. Vuelve a pulsar «Guardar el texto».',
      );
      expect(boton('Guardar el texto')!.getAttribute('aria-disabled')).not.toBe('true');
    });

    it('el 409 al quitar lo explica y, al recargar, el foco va al título', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      await pulsar('Quitar');
      await responder(409, { detail: 'Ha cambiado.' });

      expect(aviso()!.textContent).toContain(CAMBIADA);
      expect(aviso()!.textContent).toContain(
        'Recarga la ficha y, si sigue haciendo falta, vuelve a pulsar «Quitar».',
      );
      expect(document.activeElement).toBe(aviso());
      expect(boton('Quitar')!.getAttribute('aria-disabled')).toBe('true');

      await pulsar('Recargar la ficha');
      expect(document.activeElement).toBe(titulo());
      responderFicha({ textoOferta: 'Buscamos Angular', fechaUltimoCambio: NUEVA });
      await fixture.whenStable();

      expect(aviso()).toBeNull();
      expect(avisos.deshacible).not.toHaveBeenCalled();
    });

    it('al quitar, un error va al aviso (no hay campo a la vista)', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      await pulsar('Quitar');
      await responder(500);

      expect(avisos.error).toHaveBeenCalledWith(ERROR_500);
    });
  });

  describe('contador', () => {
    it('no sale con un texto corriente', async () => {
      await crear();
      await pegar('a'.repeat(5000));

      expect(elemento().querySelector('mat-hint')).toBeNull();
    });

    it('cuando falta poco sale «N de 20 000» en monoespaciada y describe el campo', async () => {
      await crear();
      await pegar('a'.repeat(18500));

      const hint = elemento().querySelector('mat-hint')!;
      expect(hint.textContent?.trim()).toBe('18 500 de 20 000');
      expect(hint.classList).toContain('font-mono');
      expect(hint.classList).not.toContain('text-error');
      expect(campo()!.getAttribute('aria-describedby')).toContain(hint.id);
    });

    it('pasado el máximo, dice cuánto sobra y se marca en rojo', async () => {
      await crear();
      await pegar('a'.repeat(21340));

      const hint = elemento().querySelector('mat-hint')!;
      expect(hint.textContent?.trim()).toBe('21 340 de 20 000 · sobran 1 340');
      expect(hint.classList).toContain('text-error');
    });
  });
});
