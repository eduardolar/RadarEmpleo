import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of, Subject } from 'rxjs';
import { CandidaturaDetalle } from '../../../candidaturas/interfaces/candidatura.interface';
import { crearDetalle } from '../../../candidaturas/utils/candidatura-de-prueba';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import { Envio } from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import { crearEnvio } from '../../utils/envio-de-prueba';
import {
  PanelEnvio,
  TEXTO_DESDE_EL_PC,
  TEXTO_NO_SALIO,
  TEXTO_PANEL_SIN_CONFIRMAR,
  TEXTO_SALIO,
  TEXTO_YA_NO_EXISTE,
} from './panel-envio';

const URL_LISTA = '/api/candidaturas/12/envios';

/** Lo que el servidor manda desde el móvil: los cuatro `puede…` a false */
function soloLectura(envio: Envio): Envio {
  return {
    ...envio,
    puedeEditar: false,
    puedeConfirmar: false,
    puedeCancelar: false,
    puedeMarcarEnviada: false,
  };
}

describe('PanelEnvio', () => {
  let fixture: ComponentFixture<PanelEnvio>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let avisos: Record<'exito' | 'error', ReturnType<typeof vi.fn>>;
  let enviadas: Envio[];

  function configurar(desdeElPc = true): void {
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(true) }));
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [PanelEnvio],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ desdeElPc }));
  }

  /** Una candidatura Preparada con la preparación Lista y estos envíos */
  async function crear(
    envios: Envio[],
    candidatura: Partial<CandidaturaDetalle> = {},
    preparacionLista = true,
    desdeElPc = true,
  ): Promise<void> {
    configurar(desdeElPc);
    enviadas = [];
    fixture = TestBed.createComponent(PanelEnvio);
    fixture.componentRef.setInput(
      'candidatura',
      crearDetalle({ id: 12, estado: 'Preparada', empresa: 'Acme', ...candidatura }),
    );
    fixture.componentRef.setInput('preparacionLista', preparacionLista);
    fixture.componentInstance.enviada.subscribe((envio) => enviadas.push(envio));
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    await fixture.whenStable();
    http.expectOne(URL_LISTA).flush(envios);
    await fixture.whenStable();
  }

  afterEach(() => {
    fixture?.destroy();
    document.body.replaceChildren();
    http.verify();
    vi.restoreAllMocks();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function texto(): string {
    return elemento().textContent!.replace(/\s+/g, ' ');
  }

  function botones(): string[] {
    return [...elemento().querySelectorAll('button')].map((b) => b.textContent!.trim());
  }

  function boton(nombre: string): HTMLButtonElement {
    return [...elemento().querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === nombre,
    )!;
  }

  function marco(): HTMLElement | null {
    return elemento().querySelector<HTMLElement>('[tabindex="-1"]');
  }

  /** El diálogo de enviar se cierra cuando lo diga el test */
  function conDialogo(): Subject<Envio | undefined> {
    const cierre = new Subject<Envio | undefined>();
    abrirDialogo.mockReturnValueOnce({ afterClosed: () => cierre });
    return cierre;
  }

  it('sin envío, en Preparada con la preparación Lista, ofrece «Enviar por correo» y abre el diálogo', async () => {
    await crear([]);
    expect(botones()).toEqual(['Enviar por correo']);

    const cierre = conDialogo();
    boton('Enviar por correo').click();

    expect(abrirDialogo.mock.calls[0][1].data).toEqual({
      candidaturaId: 12,
      empresa: 'Acme',
      puesto: crearDetalle().puesto,
    });
    cierre.next(undefined);
    cierre.complete();
    expect(enviadas).toEqual([]);
  });

  it('sin la preparación Lista, o fuera de Preparada, no enseña nada', async () => {
    await crear([], {}, false);
    expect(marco()).toBeNull();
    expect(elemento().classList).toContain('hidden');
  });

  it('fuera de Preparada no enseña nada si no hay envío', async () => {
    await crear([], { estado: 'Detectada' });
    expect(marco()).toBeNull();
  });

  it('un descartado no se enseña: vuelve a salir «Enviar por correo»', async () => {
    await crear([crearEnvio({ estado: 'Cancelada' })]);
    expect(botones()).toEqual(['Enviar por correo']);
    expect(texto()).not.toContain('Descartado');
  });

  it('al salir desde el diálogo avisa a la ficha, sin aviso propio, y el foco no cae en <body>', async () => {
    await crear([]);
    const cierre = conDialogo();
    boton('Enviar por correo').focus();
    boton('Enviar por correo').click();
    const enviado = crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' });
    // El diálogo ya lo ha dejado en el servicio
    TestBed.inject(EnviosService).obtener(5).subscribe();
    http.expectOne('/api/envios/5').flush(enviado);
    await fixture.whenStable();
    cierre.next(enviado);
    cierre.complete();
    await fixture.whenStable();

    expect(enviadas).toEqual([enviado]);
    expect(avisos.exito).not.toHaveBeenCalled();
    expect(document.activeElement).toBe(marco());
  });

  it('EsperaTuOk: «Borrador sin enviar» con «Abrir», que abre el diálogo', async () => {
    await crear([crearEnvio()]);

    expect(texto()).toContain('Borrador sin enviar para rrhh@acme.example.');
    expect(botones()).toEqual(['Abrir']);
    expect(boton('Abrir').getAttribute('aria-label')).toBe('Abrir el borrador del correo: Acme');
    boton('Abrir').click();
    expect(abrirDialogo).toHaveBeenCalledTimes(1);
  });

  it('Enviando: lo dice, sin botones', async () => {
    await crear([crearEnvio({ estado: 'Enviando' })]);

    expect(texto()).toContain('Enviando el correo a rrhh@acme.example…');
    expect(botones()).toEqual([]);
  });

  it('Enviada: «Enviado por correo a … el …» con asunto y adjuntos, sin «Deshacer»', async () => {
    await crear([crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' })], {
      estado: 'Enviada',
    });

    expect(texto()).toContain('Enviado por correo a rrhh@acme.example el 4 dic 2026, 11:05.');
    const datos = [...elemento().querySelectorAll('dd')].map((dd) =>
      dd.textContent!.replace(/\s+/g, ' ').trim(),
    );
    expect(datos[0]).toBe('Candidatura: Desarrollador .NET');
    expect(datos[1]).toContain('CV_Ejemplo_Persona_NET_Acme.pdf, Carta_Presentacion');
    expect(botones()).toEqual([]);
  });

  it('SinConfirmar: lo explica y «Sí, salió» pregunta antes y avisa a la ficha', async () => {
    await crear([crearEnvio({ estado: 'SinConfirmar', error: 'Outlook no contestó a tiempo.' })]);
    expect(texto()).toContain('Outlook no contestó a tiempo. No se sabe si el correo');
    expect(texto()).toContain(TEXTO_PANEL_SIN_CONFIRMAR);
    expect(botones()).toEqual(['Sí, salió', 'No salió']);

    abrirDialogo.mockReturnValueOnce({ afterClosed: () => of(false) });
    boton('Sí, salió').click();
    http.expectNone('/api/envios/5/ya-enviada');

    boton('Sí, salió').focus();
    boton('Sí, salió').click();
    expect(abrirDialogo.mock.calls[1][1].data.confirmar).toBe('Sí, salió');
    const peticion = http.expectOne({ method: 'POST', url: '/api/envios/5/ya-enviada' });
    expect(peticion.request.body).toEqual({});
    const final = crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' });
    peticion.flush(final);
    await fixture.whenStable();

    expect(avisos.exito).toHaveBeenCalledWith(TEXTO_SALIO);
    expect(enviadas).toEqual([final]);
    expect(botones()).toEqual([]);
    expect(document.activeElement).toBe(marco());
  });

  it('SinConfirmar: «No salió» pregunta antes y lo deja en Fallido, con «Volver a intentarlo»', async () => {
    await crear([crearEnvio({ estado: 'SinConfirmar' })]);

    boton('No salió').click();
    expect(abrirDialogo.mock.calls[0][1].data.confirmar).toBe('No salió');
    const peticion = http.expectOne({ method: 'POST', url: '/api/envios/5/no-salio' });
    expect(peticion.request.body).toEqual({});
    peticion.flush(crearEnvio({ estado: 'Fallido', error: 'Dijiste que no salió.' }));
    await fixture.whenStable();

    expect(avisos.exito).toHaveBeenCalledWith(TEXTO_NO_SALIO);
    expect(enviadas).toEqual([]);
    expect(texto()).toContain('Dijiste que no salió.');
    expect(botones()).toEqual(['Volver a intentarlo']);
  });

  it('si al confirmar ya no está sin confirmar, lo dice y no pide nada', async () => {
    await crear([crearEnvio({ estado: 'SinConfirmar' })]);
    const respuesta = new Subject<boolean>();
    abrirDialogo.mockReturnValueOnce({ afterClosed: () => respuesta });
    boton('Sí, salió').click();
    TestBed.inject(EnviosService).obtener(5).subscribe();
    http.expectOne('/api/envios/5').flush(crearEnvio({ estado: 'Fallido' }));
    respuesta.next(true);
    await fixture.whenStable();

    http.expectNone('/api/envios/5/ya-enviada');
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'Solo se puede decir si salió de un correo que está sin confirmar.',
    );
  });

  it('un 409 al confirmar sale en el panel; un 404, en un aviso', async () => {
    await crear([crearEnvio({ estado: 'SinConfirmar' })]);
    boton('Sí, salió').click();
    http
      .expectOne('/api/envios/5/ya-enviada')
      .flush(
        { detail: 'Mensaje de la API.', codigo: 'EnvioNoConfirmable' },
        { status: 409, statusText: 'Conflict' },
      );
    await fixture.whenStable();
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'Solo se puede decir si salió',
    );
    // El servicio lo relee tras el 409
    http.expectOne('/api/envios/5').flush(crearEnvio({ estado: 'SinConfirmar' }));
    await fixture.whenStable();

    boton('No salió').click();
    http
      .expectOne('/api/envios/5/no-salio')
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(avisos.error).toHaveBeenCalledWith(TEXTO_YA_NO_EXISTE);
  });

  it('rechazado (EsperaTuOk con error): el motivo y «Volver a intentarlo», que abre el diálogo', async () => {
    await crear([crearEnvio({ error: 'Outlook rechazó el correo: dirección no válida.' })]);

    expect(texto()).toContain('No salió');
    expect(texto()).toContain('No ha salido: Outlook rechazó el correo: dirección no válida.');
    expect(botones()).toEqual(['Volver a intentarlo']);
    boton('Volver a intentarlo').click();
    expect(abrirDialogo).toHaveBeenCalledTimes(1);
  });

  it('Fallido sin la candidatura en Preparada: el motivo, sin «Volver a intentarlo»', async () => {
    await crear([crearEnvio({ estado: 'Fallido', error: null })], { estado: 'Enviada' });

    expect(texto()).toContain('El correo no salió.');
    expect(botones()).toEqual([]);
  });

  describe('desde el móvil', () => {
    it('sin envío no hay «Enviar por correo»: explica que se hace en el PC', async () => {
      await crear([], {}, true, false);

      expect(botones()).toEqual([]);
      expect(texto()).toContain(TEXTO_DESDE_EL_PC);
    });

    it('un borrador se ve, sin «Abrir»', async () => {
      await crear([soloLectura(crearEnvio())], {}, true, false);

      expect(texto()).toContain('Borrador sin enviar');
      expect(botones()).toEqual([]);
      expect(texto()).toContain(TEXTO_DESDE_EL_PC);
    });

    it('sin confirmar se ve, sin «Sí, salió» ni «No salió»', async () => {
      await crear([soloLectura(crearEnvio({ estado: 'SinConfirmar' }))], {}, true, false);

      expect(texto()).toContain('Sin confirmar');
      expect(botones()).toEqual([]);
      expect(texto()).toContain(TEXTO_DESDE_EL_PC);
      expect(texto()).not.toContain(TEXTO_PANEL_SIN_CONFIRMAR);
    });

    it('enviado se ve igual que en el PC', async () => {
      await crear(
        [soloLectura(crearEnvio({ estado: 'Enviada' }))],
        { estado: 'Enviada' },
        true,
        false,
      );

      expect(texto()).toContain('Enviado por correo a rrhh@acme.example');
      expect(texto()).not.toContain(TEXTO_DESDE_EL_PC);
    });
  });
});
