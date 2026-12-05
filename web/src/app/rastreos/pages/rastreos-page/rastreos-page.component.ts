import {
  afterNextRender,
  afterRenderEffect,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  linkedSignal,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgTemplateOutlet } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { Router } from '@angular/router';
import { catchError, concatMap, EMPTY, finalize, from } from 'rxjs';
import { EstadoEjecucion } from '../../../agentes/components/estado-ejecucion/estado-ejecucion';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import { AgentesService, esTerminal } from '../../../agentes/services/agentes.service';
import { retomarConAgentes } from '../../../agentes/utils/retomar-con-agentes';
import { AVISO_GASTO } from '../../../agentes/utils/textos-ejecucion';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { CabeceraPagina } from '../../../shared/components/cabecera-pagina/cabecera-pagina';
import { SeccionPlegable } from '../../../shared/components/seccion-plegable/seccion-plegable';
import { AvisosService } from '../../../shared/services/avisos.service';
import { FechaActualService } from '../../../shared/services/fecha-actual.service';
import { diaMadrid } from '../../../shared/utils/fechas-madrid';
import { InformeRastreo } from '../../components/informe-rastreo/informe-rastreo';
import { TarjetaOferta } from '../../components/tarjeta-oferta/tarjeta-oferta';
import { OfertaRastreo } from '../../interfaces/rastreo.interface';
import { RastreosService } from '../../services/rastreos.service';
import { agruparOfertas } from '../../utils/agrupar-ofertas';
import { etiquetaRastreo, textoNuevas, textoOrigen } from '../../utils/etiqueta-rastreo';
import { CandidaturaParecida, posiblesRepetidas } from '../../utils/posibles-repetidas';
import { textoEscaneo, textoSinLeer } from '../../utils/resumen-escaneo';

const SIN_PARECIDAS: readonly CandidaturaParecida[] = [];

/** Junto al botón de Claude: el máximo de la tarea (30 min) y que no hay que quedarse esperando */
export const AVISO_RASTREO_TARDA = 'Puede tardar hasta 30 min. Puedes seguir usando la app.';

/** Junto al botón de Claude, desactivado, cuando la tarjeta de abajo ya ofrece «Reintentar» */
export const AVISO_USA_REINTENTAR = 'Usa «Reintentar» en el aviso de abajo.';

export const TEXTO_BOTON_CLAUDE = 'Buscar ofertas nuevas con Claude';

/** El estado vacío cuando no hay nada que pulsar (sin Claude, o con «Reintentar» en la tarjeta) */
const TEXTO_VACIO = 'Cuando Claude haga un rastreo desde tu PC, saldrá aquí.';

/**
 * Al volver a la página, un rastreo de Claude que terminó bien hace menos que esto se enseña (su
 * tarjeta y su resumen) y se abre: lo normal es haberse ido mientras trabajaba
 */
export const RASTREO_RECIENTE_MS = 10 * 60 * 1000;

@Component({
  imports: [
    CabeceraPagina,
    EstadoEjecucion,
    InformeRastreo,
    MatButtonModule,
    MatFormFieldModule,
    MatProgressBarModule,
    MatSelectModule,
    NgTemplateOutlet,
    SeccionPlegable,
    TarjetaOferta,
  ],
  selector: 'app-rastreos-page',
  templateUrl: './rastreos-page.component.html',
})
export default class RastreosPageComponent {
  private readonly rastreosService = inject(RastreosService);
  private readonly avisos = inject(AvisosService);
  private readonly router = inject(Router);
  private readonly fechaActual = inject(FechaActualService);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly agentes = inject(AgentesService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly tarjetaRastreo = viewChild(EstadoEjecucion);

  protected readonly rastreos = this.rastreosService.rastreos;
  protected readonly detalle = this.rastreosService.detalle;
  protected readonly seleccionado = this.rastreosService.seleccionado;
  protected readonly escaneando = this.rastreosService.escaneando;
  protected readonly cargando = this.rastreosService.cargando;
  protected readonly error = this.rastreosService.error;
  protected readonly errorEscaneo = this.rastreosService.errorEscaneo;
  protected readonly resultado = this.rastreosService.resultado;
  protected readonly ocupadas = this.rastreosService.ocupadas;

  /** Pasadas al tablero en esta visita: se quedan en su sitio para que la lista no salte */
  private readonly pasadasAhora = signal<ReadonlySet<number>>(new Set());

  /** «No me interesan las que quedan» en marcha */
  protected readonly apartando = signal(false);

  protected readonly grupos = computed(() =>
    agruparOfertas(this.detalle()?.ofertas ?? [], this.pasadasAhora()),
  );

  /** Las que quedan por decidir, sin contar las que se acaban de pasar y siguen a la vista */
  protected readonly porDecidir = computed(() =>
    this.grupos().pendientes.filter((o) => o.estado === 'Pendiente'),
  );

  protected readonly parecidas = computed(() =>
    posiblesRepetidas(this.detalle()?.ofertas ?? [], this.rastreosService.delTablero()),
  );

  protected readonly opciones = computed(() => {
    const lista = this.rastreos();
    const anio = Number(diaMadrid(this.fechaActual.ahora()).slice(0, 4));
    return lista.map((r) => ({
      id: r.id,
      etiqueta: etiquetaRastreo(r, lista, anio),
      origen: textoOrigen(r.origen),
      pendientes: r.pendientes,
    }));
  });

  /** Con este ya mirado, el rastreo más reciente que aún tiene ofertas por mirar (o null) */
  protected readonly otroPorMirar = computed(
    () => this.opciones().find((o) => o.id !== this.seleccionado() && o.pendientes > 0) ?? null,
  );

  protected readonly textoNuevas = textoNuevas;

  /** El rastreo abierto, como sale en el selector cerrado */
  protected readonly elegida = computed(
    () => this.opciones().find((o) => o.id === this.seleccionado()) ?? null,
  );

  /**
   * El titular del último escaneo. Sin ofertas nuevas («No hay nada nuevo.») se calla cuando el escaneo
   * lo ha pedido el final del rastreo de Claude, mientras Claude busca (en cola o en curso) o si el
   * rastreo abierto tiene ofertas por mirar: al lado de «3 ofertas nuevas…», de «Claude está
   * buscando…» o de las tarjetas pendientes diría lo contrario
   */
  protected readonly titularEscaneo = computed(() => {
    const resultado = this.resultado();
    if (resultado === null) {
      return null;
    }
    const callado =
      resultado.ofertasNuevas === 0 &&
      (this.escaneoDelRastreo() || this.enMarcha() || this.grupos().pendientes.length > 0);
    return callado ? null : textoEscaneo(resultado);
  });

  /** Lo que el escaneo avisa de verdad (líneas sin leer y avisos de la API): se enseña siempre */
  protected readonly avisosEscaneo = computed(() => {
    const resultado = this.resultado();
    if (resultado === null) {
      return [];
    }
    const sinLeer = textoSinLeer(resultado.lineasSinLeer);
    return sinLeer === null ? resultado.avisos : [sinLeer, ...resultado.avisos];
  });

  /**
   * Ya se ha mirado y no hay ninguno: se explica en vez de dejar la página en blanco. Mientras se
   * vuelve a mirar se queda como estaba: el estado vacío (y el botón de Claude que lleva dentro) no
   * desaparece y reaparece con cada «Actualizar»
   */
  protected readonly sinRastreos = linkedSignal<
    { mirando: boolean; hayError: boolean; cuantos: number },
    boolean
  >({
    source: () => ({
      mirando: this.escaneando() || this.cargando(),
      hayError: this.error() !== null,
      cuantos: this.rastreos().length,
    }),
    computation: ({ mirando, hayError, cuantos }, anterior) => {
      if (cuantos > 0 || hayError) {
        return false;
      }
      return mirando ? (anterior?.value ?? false) : true;
    },
  });

  protected readonly puedeLanzar = this.agentes.puedeLanzar;
  /** Sin rastreos y con Claude a mano, el botón va dentro del estado vacío y no arriba */
  protected readonly botonEnVacio = computed(() => this.sinRastreos() && this.puedeLanzar());

  /** El rastreo de Claude que se enseña: el lanzado aquí o el que seguía en marcha al entrar */
  protected readonly ejecucion = signal<EjecucionAgente | null>(null);
  private readonly perdidaId = signal<number | null>(null);
  protected readonly lanzando = signal(false);
  /** Con la versión del seguimiento; null si se ha perdido (la API ya no la encuentra) */
  private readonly ejecucionActual = computed(() => {
    const e = this.ejecucion();
    return e && this.perdidaId() !== e.id ? (this.agentes.ejecuciones().get(e.id) ?? e) : null;
  });
  protected readonly enMarcha = computed(() => {
    const e = this.ejecucionActual();
    return e !== null && !esTerminal(e);
  });
  /** No ha salido (o se ha cancelado) y la tarjeta ofrece «Reintentar»: el botón de arriba sería lo mismo dos veces */
  protected readonly conReintentar = computed(() => {
    const e = this.ejecucionActual();
    return e !== null && esTerminal(e) && e.puedeReintentar && this.agentes.disponibles();
  });
  protected readonly textoBoton = computed(() => {
    if (this.lanzando()) {
      return 'Empezando…';
    }
    return this.enMarcha() ? 'Claude está buscando…' : TEXTO_BOTON_CLAUDE;
  });
  protected readonly avisoBoton = computed(() =>
    this.conReintentar() ? AVISO_USA_REINTENTAR : `${AVISO_RASTREO_TARDA} ${AVISO_GASTO}`,
  );
  /** Lo que cuenta Claude al terminar bien (cuántas ha traído, cuáles ha dejado de lado), como texto */
  protected readonly resumenRastreo = computed(() => {
    const e = this.ejecucionActual();
    return e?.estado === 'Ok' ? e.resumen?.trim() || null : null;
  });
  /** Lo que dice el estado vacío cuando lleva el botón: qué pulsar o, si Claude ya está en ello, que espere */
  protected readonly textoVacioConClaude = computed(() => {
    if (this.lanzando() || this.enMarcha()) {
      return 'Claude está buscando: cuando termine, el primero saldrá aquí.';
    }
    // Con «Reintentar» en la tarjeta el botón está desactivado: no se manda a pulsarlo
    return this.conReintentar()
      ? TEXTO_VACIO
      : `Pulsa «${TEXTO_BOTON_CLAUDE}» y el primero saldrá aquí.`;
  });
  protected readonly textoVacio = TEXTO_VACIO;
  /** El último escaneo lo ha pedido el final del rastreo de Claude y no «Actualizar» */
  protected readonly escaneoDelRastreo = signal(false);
  // El botón no se quita mientras Claude rastrea, pero lo que pasa se cuenta en la tarjeta: el foco va
  // a ella. Un contador y no una marca: cada lanzamiento lo pide una vez y se atiende en ese pintado
  // (también con la tarjeta ya a la vista), sin quedarse guardado para saltar más tarde
  private readonly focosATarjeta = signal(0);
  private focosAtendidos = 0;
  // El rastreo que deja Claude sustituye a lo que se estaba viendo: al pintarse, el foco va a sus ofertas
  private enfocarOfertasDe: number | null = null;

  constructor() {
    // Decisión de Eduardo: al abrir la pantalla se buscan informes nuevos sin tener que pulsar nada
    this.rastreosService.escanear();
    this.rastreosService.cargarTablero();
    retomarConAgentes(() => this.retomarRastreo());

    afterRenderEffect(() => {
      const tarjeta = this.tarjetaRastreo();
      const focos = this.focosATarjeta();
      const abierto = this.detalle()?.id ?? null;
      untracked(() => {
        if (focos !== this.focosAtendidos) {
          this.focosAtendidos = focos;
          tarjeta?.enfocar();
        }
        if (abierto !== null && abierto === this.enfocarOfertasDe) {
          this.enfocarOfertasDe = null;
          this.host.nativeElement.querySelector<HTMLElement>('#titulo-ofertas')?.focus();
        }
      });
    });
  }

  protected parecidasDe(oferta: OfertaRastreo): readonly CandidaturaParecida[] {
    return this.parecidas().get(oferta.id) ?? SIN_PARECIDAS;
  }

  protected volverABuscar(): void {
    // disabledInteractive deja pasar el clic mientras busca
    if (!this.escaneando()) {
      this.enfocarOfertasDe = null;
      this.escaneoDelRastreo.set(false);
      this.rastreosService.escanear();
      this.rastreosService.cargarTablero();
    }
  }

  protected lanzarRastreo(): void {
    // disabledInteractive deja pasar el clic mientras se lanza, con uno en marcha o con «Reintentar» abajo
    if (this.lanzando() || this.enMarcha() || this.conReintentar()) {
      return;
    }
    this.enfocarOfertasDe = null;
    this.lanzando.set(true);
    // Sin cancelar al destruirse: cortar el POST a medias no deshace el rastreo (la API puede haberlo
    // encolado ya) y dejaría sin saber si se lanzó. Así el servicio lo registra y lo sigue, al volver
    // se retoma, y si la API dice que no (409), el aviso sale aunque ya se esté en otra página
    this.agentes
      .lanzarRastreo()
      .pipe(finalize(() => this.lanzando.set(false)))
      .subscribe({
        next: (e) => {
          this.focosATarjeta.update((n) => n + 1);
          this.ejecucion.set(e);
        },
        error: (error: ErrorApi) => this.avisos.error(error.mensaje),
      });
  }

  /** También para `reintentada`: la tarjeta pasa a la nueva y la página la guarda como la suya */
  protected guardarEjecucion(e: EjecucionAgente): void {
    this.ejecucion.set(e);
  }

  /**
   * En Ok, el informe ya está leído: se pide la lista y se abre el rastreo nuevo, con el foco en sus
   * ofertas. Si no sale pero ha dejado un rastreo (la app aparta todas sus ofertas), se abre también,
   * para que se vean, sin mover el foco: lo que hay que leer es el error de la tarjeta. Sin rastreo,
   * nada cambia
   */
  protected alTerminarRastreo(e: EjecucionAgente): void {
    this.ejecucion.set(e);
    const bien = e.estado === 'Ok';
    if (!bien && e.rastreoId === null) {
      return;
    }
    if (bien) {
      this.rastreosService.apuntarTareaAbierta(e.id);
      this.enfocarOfertasDe = e.rastreoId;
    }
    this.escaneoDelRastreo.set(true);
    this.rastreosService.escanear(e.rastreoId);
  }

  protected alPerderRastreo(id: number): void {
    this.perdidaId.set(id);
  }

  protected elegir(id: number): void {
    // Ha elegido otro: el foco ya no tiene que irse a las ofertas del de Claude cuando llegue
    this.enfocarOfertasDe = null;
    this.rastreosService.seleccionar(id);
  }

  protected detectar(oferta: OfertaRastreo): void {
    this.pasadasAhora.update((ids) => new Set(ids).add(oferta.id));
    // El botón pulsado desaparece: el foco se queda en la tarjeta, que sigue en su sitio
    this.enfocar(`[data-oferta="${oferta.id}"]`);
    // Sin cancelar al destruirse: salir de la página no debe perder la candidatura que se está creando
    this.rastreosService.detectar(oferta).subscribe({
      next: (resultado) =>
        this.avisos.exito(
          resultado.yaExistia ? 'Ya estaba en el tablero.' : 'Añadida al tablero.',
          {
            texto: 'Abrir ficha',
            alPulsar: () => void this.router.navigate(['/candidaturas', resultado.candidaturaId]),
          },
        ),
      error: (error: ErrorApi) => this.avisos.error(error.mensaje),
    });
  }

  protected ignorar(oferta: OfertaRastreo): void {
    // La tarjeta se va al final: el foco pasa a la siguiente (o a la anterior si era la última)
    const lista = this.grupos().pendientes;
    const posicion = lista.findIndex((o) => o.id === oferta.id);
    const vecina = lista[posicion + 1] ?? lista[posicion - 1];
    this.enfocar(vecina ? `[data-oferta="${vecina.id}"]` : '#titulo-ofertas');

    this.rastreosService.ignorar(oferta).subscribe({
      error: (error: ErrorApi) => this.avisos.error(error.mensaje),
    });
  }

  /**
   * «No me interesan las que quedan»: aparta de una vez las que quedan, una detrás de otra para no
   * saturar la API. Se pueden recuperar desde «No me interesan», así que no se pide confirmación.
   */
  protected ignorarLasDemas(): void {
    const demas = this.porDecidir().filter((o) => !this.ocupadas().has(o.id));
    if (this.apartando() || demas.length === 0) {
      return;
    }
    this.apartando.set(true);
    this.enfocar('#titulo-ofertas');
    let fallos = 0;

    from(demas)
      .pipe(
        concatMap((oferta) =>
          this.rastreosService.ignorar(oferta).pipe(
            catchError(() => {
              fallos++;
              return EMPTY;
            }),
          ),
        ),
        finalize(() => this.apartando.set(false)),
      )
      .subscribe({
        complete: () => {
          const apartadas = demas.length - fallos;
          if (fallos > 0) {
            this.avisos.error(
              `${fallos === 1 ? 'No se ha podido apartar 1 oferta' : `No se han podido apartar ${fallos} ofertas`}. Vuelve a probar.`,
            );
          } else {
            this.avisos.exito(
              `${apartadas === 1 ? '1 oferta movida' : `${apartadas} ofertas movidas`} a «No me interesan».`,
            );
          }
        },
      });
  }

  /**
   * Al entrar se retoma el rastreo que siga en marcha. Si terminó bien hace poco (mientras Eduardo
   * estaba en otra página), se enseña su tarjeta con el resumen y se abre su rastreo, una sola vez.
   * Lo demás ya terminado no se enseña
   */
  private retomarRastreo(): void {
    this.agentes
      .ultimaDe('Rastreo')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (e) => {
          if (!e || this.ejecucion() !== null) {
            return;
          }
          if (!esTerminal(e)) {
            this.ejecucion.set(e);
          } else if (
            e.estado === 'Ok' &&
            e.rastreoId !== null &&
            this.terminadaHacePoco(e) &&
            !this.rastreosService.tareaYaAbierta(e.id) &&
            // Solo si se abre (o queda pedido para la lista que está llegando) se da por enseñada
            this.rastreosService.abrir(e.rastreoId)
          ) {
            this.rastreosService.apuntarTareaAbierta(e.id);
            this.ejecucion.set(e);
          }
        },
        // Sin la última se puede lanzar igual: la API devuelve la que esté en marcha
        error: () => undefined,
      });
  }

  /** Instantes, no días del calendario: no depende de la zona */
  private terminadaHacePoco(e: EjecucionAgente): boolean {
    // Al día: en una pestaña que lleva rato abierta, `ahora()` puede ser de hace horas
    const hace = this.fechaActual.ponerAlDia().getTime() - Date.parse(e.fin ?? e.fechaAlta);
    return hace >= 0 && hace <= RASTREO_RECIENTE_MS;
  }

  /** Tras el próximo pintado, pone el foco en ese elemento de la página (si sigue ahí) */
  private enfocar(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }
}
