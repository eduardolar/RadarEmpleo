import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { firstValueFrom, NEVER, Subject } from 'rxjs';
import { AvisoDeshacer } from '../components/aviso-deshacer/aviso-deshacer';
import {
  AvisoSueltoPedido,
  AvisosService,
  DURACION_DESHACER_MS,
  TOPE_COLA_SUELTOS,
} from './avisos.service';

describe('AvisosService', () => {
  describe('lo que pide al snackbar', () => {
    let service: AvisosService;
    let open: ReturnType<typeof vi.fn>;
    let openFromComponent: ReturnType<typeof vi.fn>;
    /** Un Subject por aviso abierto, para pulsar la acción de cada uno por separado */
    let acciones: Subject<void>[];

    beforeEach(() => {
      acciones = [];
      open = vi.fn(() => {
        const accion = new Subject<void>();
        acciones.push(accion);
        return { onAction: () => accion.asObservable(), afterDismissed: () => NEVER };
      });
      openFromComponent = vi.fn(() => ({ afterDismissed: () => NEVER }));
      TestBed.configureTestingModule({
        providers: [{ provide: MatSnackBar, useValue: { open, openFromComponent } }],
      });
      service = TestBed.inject(AvisosService);
    });

    describe('exito', () => {
      it('sin acción: solo el mensaje, sin botón, 3 segundos', () => {
        service.exito('Candidatura guardada.');

        expect(open).toHaveBeenCalledExactlyOnceWith('Candidatura guardada.', undefined, {
          duration: 3000,
        });
      });

      it('no se anuncia como urgente ni lleva el estilo de error', () => {
        service.exito('Candidatura guardada.');

        const config = open.mock.calls[0][2];
        expect(config.politeness).toBeUndefined();
        expect(config.panelClass).toBeUndefined();
      });

      it('con acción: lleva su botón y dura 8 segundos', () => {
        service.exito('Candidatura guardada.', { texto: 'Ver ficha', alPulsar: vi.fn() });

        expect(open).toHaveBeenCalledExactlyOnceWith('Candidatura guardada.', 'Ver ficha', {
          duration: 8000,
        });
      });

      it('la acción solo se ejecuta al pulsar el botón, una vez por pulsación', () => {
        const alPulsar = vi.fn();
        service.exito('Candidatura guardada.', { texto: 'Ver ficha', alPulsar });
        expect(alPulsar).not.toHaveBeenCalled();

        acciones[0].next();

        expect(alPulsar).toHaveBeenCalledTimes(1);
        expect(alPulsar).toHaveBeenCalledWith();
      });

      it('si el aviso se cierra sin pulsar, la acción no se ejecuta', () => {
        const alPulsar = vi.fn();
        service.exito('Candidatura guardada.', { texto: 'Ver ficha', alPulsar });

        acciones[0].complete();

        expect(alPulsar).not.toHaveBeenCalled();
      });

      it('con dos avisos seguidos, cada botón ejecuta su propia acción', () => {
        const primera = vi.fn();
        const segunda = vi.fn();
        service.exito('Primero.', { texto: 'Uno', alPulsar: primera });
        service.exito('Segundo.', { texto: 'Dos', alPulsar: segunda });

        acciones[1].next();

        expect(segunda).toHaveBeenCalledTimes(1);
        expect(primera).not.toHaveBeenCalled();
      });

      it('con mensaje vacío lo pasa tal cual (no lo rellena ni lo descarta)', () => {
        service.exito('');

        expect(open).toHaveBeenCalledExactlyOnceWith('', undefined, { duration: 3000 });
      });

      it('una acción con texto vacío cuenta como acción: 8 segundos', () => {
        service.exito('Guardado.', { texto: '', alPulsar: vi.fn() });

        expect(open).toHaveBeenCalledExactlyOnceWith('Guardado.', '', { duration: 8000 });
      });
    });

    describe('neutroLargo', () => {
      it('dura 8 segundos como un error, con «Cerrar», pero sin su estilo ni urgencia', () => {
        service.neutroLargo('Los documentos están aprobados.');

        expect(open).toHaveBeenCalledExactlyOnceWith('Los documentos están aprobados.', 'Cerrar', {
          duration: 8000,
        });
      });
    });

    describe('error', () => {
      it('lleva «Cerrar», dura 8 segundos, estilo de error y se anuncia en seguida', () => {
        service.error('No se ha podido guardar.');

        expect(open).toHaveBeenCalledExactlyOnceWith('No se ha podido guardar.', 'Cerrar', {
          duration: 8000,
          panelClass: 'aviso-error',
          politeness: 'assertive',
        });
      });

      it('pulsar «Cerrar» no necesita nada más del servicio (no se suscribe a la acción)', () => {
        service.error('No se ha podido guardar.');

        expect(acciones[0].observed).toBe(false);
      });

      it('con mensaje vacío lo pasa tal cual', () => {
        service.error('');

        expect(open.mock.calls[0][0]).toBe('');
      });
    });

    describe('deshacible', () => {
      it('abre el aviso con «Deshacer» con el mensaje y la función, 8 segundos', () => {
        const deshacer = vi.fn(() => true);

        service.deshacible('«Backend .NET» pasa a Enviada.', deshacer);

        expect(DURACION_DESHACER_MS).toBe(8000);
        expect(openFromComponent).toHaveBeenCalledExactlyOnceWith(AvisoDeshacer, {
          data: { mensaje: '«Backend .NET» pasa a Enviada.', deshacer, otra: undefined },
          duration: DURACION_DESHACER_MS,
        });
        expect(open).not.toHaveBeenCalled();
      });

      it('pasa la otra acción al aviso', () => {
        const deshacer = vi.fn(() => true);
        const otra = { texto: 'Añadir nota', alPulsar: vi.fn() };

        service.deshacible('Movida.', deshacer, otra);

        expect(openFromComponent.mock.calls[0][1].data).toEqual({
          mensaje: 'Movida.',
          deshacer,
          otra,
        });
      });

      it('no deshace ni ejecuta la otra acción por abrirse', () => {
        const deshacer = vi.fn(() => true);
        const otra = { texto: 'Añadir nota', alPulsar: vi.fn() };

        service.deshacible('Movida.', deshacer, otra);

        expect(deshacer).not.toHaveBeenCalled();
        expect(otra.alPulsar).not.toHaveBeenCalled();
      });

      it('no se anuncia como urgente ni lleva el estilo de error', () => {
        service.deshacible('Movida.', () => true);

        const config = openFromComponent.mock.calls[0][1];
        expect(config.politeness).toBeUndefined();
        expect(config.panelClass).toBeUndefined();
      });
    });
  });

  describe('con el snackbar de verdad', () => {
    let service: AvisosService;
    let snackBar: MatSnackBar;

    beforeEach(() => {
      TestBed.configureTestingModule({
        providers: [{ provide: MatDialog, useValue: { openDialogs: [] } }],
      });
      service = TestBed.inject(AvisosService);
      snackBar = TestBed.inject(MatSnackBar);
    });

    afterEach(() => {
      snackBar.dismiss();
      vi.useRealTimers();
    });

    async function abierto(): Promise<HTMLElement> {
      TestBed.tick();
      await firstValueFrom(service.abierto!.afterOpened());
      return document.querySelector<HTMLElement>('.mat-mdc-snack-bar-container')!;
    }

    function botones(aviso: HTMLElement): HTMLButtonElement[] {
      return [...aviso.querySelectorAll('button')];
    }

    it('éxito: enseña el mensaje, sin botón, y se anuncia con educación', async () => {
      service.exito('Candidatura guardada.');
      const aviso = await abierto();

      expect(aviso.textContent).toContain('Candidatura guardada.');
      expect(botones(aviso)).toHaveLength(0);
      expect(aviso.querySelector('[aria-live]')?.getAttribute('aria-live')).toBe('polite');
    });

    it('éxito con acción: el botón ejecuta la acción y cierra el aviso', async () => {
      const alPulsar = vi.fn();
      service.exito('Candidatura guardada.', { texto: 'Ver ficha', alPulsar });
      const aviso = await abierto();
      const cerrado = firstValueFrom(service.abierto!.afterDismissed());

      const [boton] = botones(aviso);
      expect(boton.textContent?.trim()).toBe('Ver ficha');
      boton.click();

      expect(alPulsar).toHaveBeenCalledTimes(1);
      expect(await cerrado).toEqual({ dismissedByAction: true });
    });

    it('error: lleva «Cerrar», el estilo de error y se anuncia en seguida', async () => {
      service.error('No se ha podido guardar.');
      const aviso = await abierto();

      expect(aviso.classList).toContain('aviso-error');
      expect(botones(aviso).map((b) => b.textContent?.trim())).toEqual(['Cerrar']);
      expect(aviso.querySelector('[aria-live]')?.getAttribute('aria-live')).toBe('assertive');
    });

    describe('suelto', () => {
      const verFicha = (alPulsar = vi.fn()) => ({ texto: 'Ver ficha', alPulsar });
      function pedido(
        mensaje: string,
        cambios: Partial<AvisoSueltoPedido> = {},
      ): AvisoSueltoPedido {
        return {
          clave: mensaje,
          mensaje,
          accion: verFicha(),
          tono: 'neutro',
          vigente: () => true,
          ...cambios,
        };
      }
      async function cerrarElDeLaVista(): Promise<void> {
        const ref = service.abierto!;
        ref.dismiss();
        await firstValueFrom(ref.afterDismissed());
      }
      async function cerrarConLaX(aviso: HTMLElement): Promise<void> {
        const ref = service.abierto!;
        botones(aviso)[1].click();
        await firstValueFrom(ref.afterDismissed());
      }

      it('lleva su acción y «Cerrar» y en tono neutro se anuncia con educación', async () => {
        const alPulsar = vi.fn();
        service.suelto(pedido('Ha terminado.', { accion: verFicha(alPulsar) }));
        const aviso = await abierto();

        expect(botones(aviso).map((b) => b.textContent?.trim())).toEqual(['Ver ficha', 'Cerrar']);
        expect(aviso.querySelector('[aria-live]')?.getAttribute('aria-live')).toBe('polite');
        expect(aviso.classList).not.toContain('aviso-error');

        botones(aviso)[0].click();
        expect(alPulsar).toHaveBeenCalledTimes(1);
      });

      it('no caduca: da tiempo a leerlo y a llegar con el teclado', async () => {
        vi.useFakeTimers();
        service.suelto(pedido('Ha terminado.'));
        TestBed.tick();
        const cerrar = vi.spyOn(service.abierto!, 'dismiss');

        await vi.advanceTimersByTimeAsync(10 * 60_000);

        expect(cerrar).not.toHaveBeenCalled();
      });

      it('en tono de error se anuncia en seguida y con el estilo de error', async () => {
        service.suelto(pedido('No ha salido.', { tono: 'error' }));
        const aviso = await abierto();

        expect(aviso.classList).toContain('aviso-error');
        expect(aviso.querySelector('[aria-live]')?.getAttribute('aria-live')).toBe('assertive');
      });

      it('no pisa un «Deshacer»: espera a que se cierre', async () => {
        service.deshacible('Movida.', () => true);
        await abierto();
        const deshacer = service.abierto!;

        service.suelto(pedido('Ha terminado.'));
        expect(service.abierto).toBe(deshacer);

        deshacer.dismiss();
        await firstValueFrom(deshacer.afterDismissed());
        const aviso = await abierto();
        expect(aviso.textContent).toContain('Ha terminado.');
      });

      it('dos seguidos salen uno detrás de otro, sin perder el primero', async () => {
        service.suelto(pedido('Primera.'));
        service.suelto(pedido('Segunda.'));
        const primero = await abierto();
        expect(primero.textContent).toContain('Primera.');

        await cerrarConLaX(primero);
        const segundo = await abierto();
        expect(segundo.textContent).toContain('Segunda.');
      });

      it('uno nuevo de la misma clave sustituye al que espera, en su sitio', async () => {
        service.deshacible('Movida.', () => true);
        await abierto();
        service.suelto(pedido('Lista.', { clave: 'preparacion:1' }));
        service.suelto(pedido('Otra.'));
        service.suelto(pedido('Con fallos.', { clave: 'preparacion:1' }));

        await cerrarElDeLaVista();
        const primero = await abierto();
        expect(primero.textContent).toContain('Con fallos.');
        await cerrarConLaX(primero);
        const segundo = await abierto();
        expect(segundo.textContent).toContain('Otra.');
        await cerrarConLaX(segundo);
        expect(service.abierto).toBeNull();
      });

      it('uno nuevo de la misma clave sustituye al que está a la vista, sin que este vuelva', async () => {
        service.suelto(pedido('Lista.', { clave: 'preparacion:1' }));
        const viejo = service.abierto!;
        await abierto();

        service.suelto(pedido('Con fallos.', { clave: 'preparacion:1' }));
        await firstValueFrom(viejo.afterDismissed());
        const nuevo = await abierto();
        expect(nuevo.textContent).toContain('Con fallos.');

        await cerrarConLaX(nuevo);
        expect(service.abierto).toBeNull();
      });

      it('el que sustituye al de la vista conserva su turno, delante de los que esperan', async () => {
        service.suelto(pedido('Lista.', { clave: 'preparacion:1' }));
        const viejo = service.abierto!;
        await abierto();
        service.suelto(pedido('Otra.'));

        service.suelto(pedido('Con fallos.', { clave: 'preparacion:1' }));
        await firstValueFrom(viejo.afterDismissed());
        const nuevo = await abierto();
        expect(nuevo.textContent).toContain('Con fallos.');
        await cerrarConLaX(nuevo);
        expect((await abierto()).textContent).toContain('Otra.');
      });

      it('descartar quita el que espera y cierra el de la vista, sin que vuelva', async () => {
        service.suelto(pedido('Lista.', { clave: 'preparacion:1' }));
        const visible = service.abierto!;
        await abierto();
        service.suelto(pedido('Con fallos.', { clave: 'preparacion:2' }));

        service.descartar('preparacion:2');
        service.descartar('preparacion:1');
        await firstValueFrom(visible.afterDismissed());

        expect(service.abierto).toBeNull();
      });

      it('justo antes de enseñarlo mira si sigue valiendo: si no, lo descarta y pasa al siguiente', async () => {
        let vale = true;
        service.deshacible('Movida.', () => true);
        await abierto();
        service.suelto(pedido('Ya no vale.', { vigente: () => vale }));
        service.suelto(pedido('Sí vale.'));

        vale = false;
        await cerrarElDeLaVista();
        const aviso = await abierto();
        expect(aviso.textContent).toContain('Sí vale.');
        await cerrarConLaX(aviso);
        expect(service.abierto).toBeNull();
      });

      it(`si esperan más de ${TOPE_COLA_SUELTOS}, se pierde el más viejo`, async () => {
        expect(TOPE_COLA_SUELTOS).toBe(3);
        service.deshacible('Movida.', () => true);
        await abierto();
        ['Uno.', 'Dos.', 'Tres.', 'Cuatro.'].forEach((m) => service.suelto(pedido(m)));

        await cerrarElDeLaVista();
        for (const esperado of ['Dos.', 'Tres.', 'Cuatro.']) {
          const aviso = await abierto();
          expect(aviso.textContent).toContain(esperado);
          await cerrarConLaX(aviso);
        }
        expect(service.abierto).toBeNull();
      });

      it('si lo tapa un aviso del usuario, vuelve cuando ese se cierra', async () => {
        service.suelto(pedido('Ha terminado.'));
        await abierto();

        service.exito('Nota añadida.');
        const propio = await abierto();
        expect(propio.textContent).toContain('Nota añadida.');

        await cerrarElDeLaVista();
        const otraVez = await abierto();
        expect(otraVez.textContent).toContain('Ha terminado.');
      });

      it('uno de error que vuelve tras quedar tapado ya no se anuncia con urgencia', async () => {
        service.suelto(pedido('No ha salido.', { tono: 'error' }));
        await abierto();

        service.exito('Nota añadida.');
        await abierto();
        await cerrarElDeLaVista();
        const otraVez = await abierto();

        expect(otraVez.textContent).toContain('No ha salido.');
        expect(otraVez.classList).toContain('aviso-error');
        expect(otraVez.querySelector('[aria-live]')?.getAttribute('aria-live')).toBe('polite');
      });
    });

    it('un aviso nuevo sustituye al que estaba a la vista, y su acción ya no se ejecuta', async () => {
      const primera = vi.fn();
      service.exito('Primero.', { texto: 'Uno', alPulsar: primera });
      await abierto();
      const referenciaPrimera = service.abierto!;
      const primeraCerrada = firstValueFrom(referenciaPrimera.afterDismissed());

      service.error('Segundo.');
      const aviso = await abierto();

      expect(await primeraCerrada).toEqual({ dismissedByAction: false });
      expect(service.abierto).not.toBe(referenciaPrimera);
      expect(aviso.textContent).toContain('Segundo.');
      expect(aviso.textContent).not.toContain('Primero.');
      referenciaPrimera.dismissWithAction();
      expect(primera).not.toHaveBeenCalled();
    });

    it.each([
      { tipo: 'éxito', abrir: () => service.exito('Guardado.'), duracion: 3000 },
      {
        tipo: 'éxito con acción',
        abrir: () => service.exito('Guardado.', { texto: 'Ver', alPulsar: vi.fn() }),
        duracion: 8000,
      },
      { tipo: 'error', abrir: () => service.error('Ha fallado.'), duracion: 8000 },
      {
        tipo: 'deshacible',
        abrir: () => service.deshacible('Movida.', () => true),
        duracion: DURACION_DESHACER_MS,
      },
    ])('$tipo empieza a cerrarse solo a los $duracion ms', async ({ abrir, duracion }) => {
      vi.useFakeTimers();
      abrir();
      TestBed.tick();
      const referencia = service.abierto!;
      // La cuenta empieza al terminar la animación de entrada, y la de salida añade su tiempo:
      // por eso se espera a que esté abierto y se espía el inicio del cierre
      const cerrar = vi.spyOn(referencia, 'dismiss');
      const cerrado = vi.fn();
      referencia.afterDismissed().subscribe(cerrado);
      let abiertoEn: number | undefined;
      referencia.afterOpened().subscribe(() => (abiertoEn = Date.now()));
      // La entrada termina como mucho a los 200 ms (el plan B de Material si no llega animationend)
      await vi.advanceTimersByTimeAsync(200);
      expect(abiertoEn).toBeDefined();
      const restante = abiertoEn! + duracion - Date.now();

      await vi.advanceTimersByTimeAsync(restante - 1);
      expect(cerrar).not.toHaveBeenCalled();

      await vi.advanceTimersByTimeAsync(1);
      expect(cerrar).toHaveBeenCalledTimes(1);

      await vi.runAllTimersAsync();
      expect(cerrado).toHaveBeenCalledTimes(1);
    });
  });
});
