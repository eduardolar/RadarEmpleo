import {
  afterNextRender,
  afterRenderEffect,
  Component,
  computed,
  DestroyRef,
  DOCUMENT,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  numberAttribute,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  FormControl,
  FormGroup,
  FormGroupDirective,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Title } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';
import { filter, finalize, switchMap } from 'rxjs';
import { EstadoEjecucion } from '../../../agentes/components/estado-ejecucion/estado-ejecucion';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import { AgentesService, esTerminal } from '../../../agentes/services/agentes.service';
import { AVISO_GASTO } from '../../../agentes/utils/textos-ejecucion';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { PanelDocumentos } from '../../../documentos/components/panel-documentos/panel-documentos';
import { PanelEnvio } from '../../../envios/components/panel-envio/panel-envio';
import { EnviosService } from '../../../envios/services/envios.service';
import {
  correoEnMarcha,
  envioQueSeVe,
  portalPrevisto,
  vistaEnvio,
} from '../../../envios/utils/vista-envio';
import { abrirDialogoPreparar } from '../../../preparaciones/components/dialogo-preparar/dialogo-preparar';
import { PanelPreparacion } from '../../../preparaciones/components/panel-preparacion/panel-preparacion';
import { Preparacion } from '../../../preparaciones/interfaces/preparacion.interface';
import { PreparacionesService } from '../../../preparaciones/services/preparaciones.service';
import {
  AVISO_GASTO_PREPARAR,
  soloFaltaCopiar,
  TEXTO_DOCUMENTO_CORREGIDO,
  textoEstadoPreparacion,
  textoListaPara,
  textoFinRevision,
  hayQueRevisarAMano,
} from '../../../preparaciones/utils/textos-preparacion';
import { TarjetaRecordatorio } from '../../../recordatorios/components/tarjeta-recordatorio/tarjeta-recordatorio';
import { AccionesRecordatorioService } from '../../../recordatorios/services/acciones-recordatorio.service';
import { tipoInicialSegunEstado } from '../../../recordatorios/utils/tipo-inicial';
import { confirmar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { EnlaceVolver } from '../../../shared/components/enlace-volver/enlace-volver';
import { TextoMarkdown } from '../../../shared/components/texto-markdown/texto-markdown';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { AvisosService } from '../../../shared/services/avisos.service';
import { FechaActualService } from '../../../shared/services/fecha-actual.service';
import { diaMadrid } from '../../../shared/utils/fechas-madrid';
import {
  aplicarErroresServidor,
  mensajeError,
  obligatorio,
} from '../../../shared/utils/validadores';
import { abrirDialogoCandidatura } from '../../components/dialogo-candidatura/dialogo-candidatura';
import { PanelTextoOferta } from '../../components/panel-texto-oferta/panel-texto-oferta';
import {
  CandidaturaDetalle,
  Encaje,
  EstadoCandidatura,
  Nota,
  Recordatorio,
} from '../../interfaces/candidatura.interface';
import { CambioEstadoService, ResultadoMovimiento } from '../../services/cambio-estado.service';
import { CandidaturasService } from '../../services/candidaturas.service';
import { CAMPO_NOTA, MAXIMO_NOTA } from '../../utils/campos-candidatura';
import { AccionEstado, accionesEstado } from '../../utils/acciones-estado';
import { diasEnEstado, textoDiasEnEstado } from '../../utils/dias-en-estado';
import {
  ETIQUETAS_ENCAJE,
  ETIQUETAS_ESTADO,
  ETIQUETAS_MODALIDAD,
  ETIQUETAS_MOTIVO_DESCARTE,
  ETIQUETAS_ORIGEN,
  ETIQUETAS_TIPO_RECORDATORIO,
} from '../../utils/etiquetas';
import { lineaDeTiempo } from '../../utils/linea-de-tiempo';
import { esEstadoFinal } from '../../utils/transiciones-permitidas';

@Component({
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatMenuModule,
    MatProgressBarModule,
    FechaMadridPipe,
    PanelDocumentos,
    EnlaceVolver,
    TarjetaRecordatorio,
    EstadoEjecucion,
    TextoMarkdown,
    PanelPreparacion,
    PanelEnvio,
    PanelTextoOferta,
  ],
  selector: 'app-ficha-page',
  templateUrl: './ficha-page.component.html',
})
export default class FichaPageComponent {
  private readonly candidaturasService = inject(CandidaturasService);
  private readonly cambioEstado = inject(CambioEstadoService);
  private readonly accionesRecordatorio = inject(AccionesRecordatorioService);
  private readonly dialog = inject(MatDialog);
  private readonly avisos = inject(AvisosService);
  private readonly router = inject(Router);
  private readonly titulo = inject(Title);
  private readonly fechaActual = inject(FechaActualService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly agentes = inject(AgentesService);
  private readonly preparaciones = inject(PreparacionesService);
  private readonly sistema = inject(SistemaService);
  private readonly envios = inject(EnviosService);
  private readonly documento = inject(DOCUMENT);
  private readonly inicio = viewChild.required<ElementRef<HTMLElement>>('inicio');
  private readonly estadoActual = viewChild<ElementRef<HTMLElement>>('estadoActual');
  private readonly bloqueAcciones = viewChild<ElementRef<HTMLElement>>('bloqueAcciones');
  private readonly elementoNota = viewChild<ElementRef<HTMLTextAreaElement>>('entradaNota');
  private readonly tituloHistorial = viewChild<ElementRef<HTMLElement>>('tituloHistorial');
  private readonly tituloRecordatorios = viewChild<ElementRef<HTMLElement>>('tituloRecordatorios');
  private readonly tarjetaAnalisis = viewChild(EstadoEjecucion);
  // read: con la referencia en un mat-button, sin él llegaría el componente y no el elemento
  private readonly botonAnalizar = viewChild('botonAnalizar', { read: ElementRef<HTMLElement> });
  private readonly botonDescartarCerrada = viewChild('botonDescartarCerrada', {
    read: ElementRef<HTMLElement>,
  });
  private readonly botonPreparar = viewChild('botonPreparar', { read: ElementRef<HTMLElement> });
  private readonly panelPreparacion = viewChild(PanelPreparacion);
  private readonly panelTextoOferta = viewChild(PanelTextoOferta);

  /** Viene de la ruta /candidaturas/:id (withComponentInputBinding) */
  readonly id = input.required({ transform: numberAttribute });

  protected readonly candidatura = this.candidaturasService.detalle;
  protected readonly cargando = this.candidaturasService.cargandoDetalle;
  protected readonly error = this.candidaturasService.errorDetalle;
  protected readonly cambiando = this.cambioEstado.cambiando;
  protected readonly bloqueado = this.cambioEstado.bloqueado;

  protected readonly etiquetas = {
    estado: ETIQUETAS_ESTADO,
    modalidad: ETIQUETAS_MODALIDAD,
    encaje: ETIQUETAS_ENCAJE,
    motivo: ETIQUETAS_MOTIVO_DESCARTE,
    origen: ETIQUETAS_ORIGEN,
    recordatorio: ETIQUETAS_TIPO_RECORDATORIO,
  };

  /** El detalle de la modalidad, salvo que repita la etiqueta («Remoto / Remoto») */
  protected readonly modalidadDetalle = computed(() => {
    const c = this.candidatura();
    const detalle = c?.modalidadDetalle?.trim();
    if (!c || !detalle) {
      return null;
    }
    const normalizar = (texto: string) => texto.replace(/\s+/g, ' ').trim().toLowerCase();
    return normalizar(detalle) === normalizar(ETIQUETAS_MODALIDAD[c.modalidad]) ? null : detalle;
  });

  protected readonly diasEnEstado = computed(() => {
    const c = this.candidatura();
    return c
      ? textoDiasEnEstado(diasEnEstado(c.fechaEstado, this.fechaActual.ahora())).toLowerCase()
      : '';
  });

  private readonly acciones = computed(() => {
    const c = this.candidatura();
    return c ? accionesEstado(c.estado, c.estadosPosibles) : [];
  });
  /** Botones de cambio de estado: el siguiente paso primero y destacado, luego lo habitual */
  protected readonly accionesALaVista = computed(() =>
    this.acciones()
      .filter((a) => !a.enMasOpciones)
      .map((a): AccionEstado & { motivo?: string } =>
        a.destino === 'Enviada' ? this.marcarEnviada(a) : a,
      ),
  );
  protected readonly masOpciones = computed(() => this.acciones().filter((a) => a.enMasOpciones));

  protected readonly lineaDeTiempo = computed(() => {
    const c = this.candidatura();
    return c ? lineaDeTiempo(c.historial, c.notas) : [];
  });

  /** El día de Madrid de hoy: decide qué recordatorios salen como vencidos */
  protected readonly hoy = computed(() => diaMadrid(this.fechaActual.ahora()));

  /** Descartada o cerrada: no se apuntan recordatorios nuevos y los que tenga no salen en Hoy */
  protected readonly fueraDelProceso = computed(() => {
    const c = this.candidatura();
    return c !== null && esEstadoFinal(c.estado);
  });
  protected readonly hayPendientesOcultos = computed(
    () => this.fueraDelProceso() && (this.candidatura()?.recordatorios ?? []).some((r) => !r.hecho),
  );

  /** El análisis del encaje que se enseña: el lanzado aquí o el que seguía en marcha al entrar */
  private readonly _analisis = signal<EjecucionAgente | null>(null);
  protected readonly analisis = computed(() => {
    const e = this._analisis();
    return e?.candidaturaId === this.id() ? e : null;
  });
  private readonly perdidoId = signal<number | null>(null);
  protected readonly lanzandoAnalisis = signal(false);
  /** La ficha que se recarga tras un análisis: el aviso compara el encaje de antes con el que traiga */
  private readonly avisarEncajeDe = signal<{
    id: number;
    antes: Encaje;
    /** Se pidió desde «Preparar CV y carta»: el aviso ofrece volver a él */
    paraPreparar: boolean;
  } | null>(null);
  /** El análisis lanzado desde el diálogo de preparar (su candidatura): al acabar bien, se ofrece preparar */
  private prepararTrasAnalisis: number | null = null;

  /** Con la versión del seguimiento; null si se ha perdido (la API ya no la encuentra) */
  private readonly analisisActual = computed(() => {
    const e = this.analisis();
    return e && this.perdidoId() !== e.id ? (this.agentes.ejecuciones().get(e.id) ?? e) : null;
  });
  private readonly puedeAnalizar = computed(
    () => this.agentes.puedeLanzar() && this.candidatura() !== null && !this.fueraDelProceso(),
  );
  private readonly ultimaPreparacion = computed(() => this.preparaciones.ultimaDe(this.id()));
  /** La última, si la API ya no la encuentra: el panel lo dice en vez de desaparecer */
  protected readonly preparacionPerdida = computed(() => this.preparaciones.perdidaDe(this.id()));
  /** La que enseña el panel: la que trabaja o la última que acabó (una cancelada no) */
  protected readonly preparacion = computed(() => {
    const perdida = this.preparacionPerdida();
    if (perdida) {
      return perdida;
    }
    const p = this.ultimaPreparacion();
    return p && p.estado !== 'Cancelada' ? p : null;
  });
  /** Sus PDF son los que se adjuntan al enviarla por correo */
  protected readonly preparacionLista = computed(() => {
    const p = this.preparacion();
    return p?.estado === 'Lista' && p !== this.preparacionPerdida();
  });
  private readonly desdeElPc = computed(() => this.sistema.info()?.desdeElPc !== false);
  private readonly correo = computed(() => envioQueSeVe(this.envios.ultimoDe(this.id())));
  /** El panel del correo ofrece enviarla: «Marcar enviada» deja de ser la acción principal */
  private readonly ofreceEnviarCorreo = computed(() => {
    const c = this.candidatura();
    return (
      c !== null &&
      this.desdeElPc() &&
      vistaEnvio(this.correo(), c.estado, this.preparacionLista(), true) === 'nuevo'
    );
  });
  /** Hay un correo sin acabar: antes de marcarla a mano hay que decir si salió */
  protected readonly correoEnMarcha = computed(() => correoEnMarcha(this.correo()));
  /** Por qué no se puede marcar enviada a mano con el correo a medias */
  private readonly motivoNoMarcarEnviada = computed(() =>
    this.correo()?.estado === 'EsperaTuOk'
      ? 'Hay un correo sin enviar para esta candidatura: ábrelo en la ficha y envíalo o descártalo.'
      : 'Antes, di en la ficha de la candidatura si el correo salió o no.',
  );
  /**
   * Qué dice la preparación Lista de lo siguiente: enviarla con el botón de arriba (el portal si es el
   * previsto), o nada si ya va
   */
  protected readonly pasoEnvio = computed(() => {
    const estado = this.candidatura()?.estado;
    if ((estado !== 'Detectada' && estado !== 'Preparada') || this.correoEnMarcha()) {
      return 'hecho';
    }
    if (!this.ofreceEnviarCorreo()) {
      return 'otro';
    }
    return portalPrevisto(this.envios.canalesDe(this.id())) ? 'portal' : 'correo';
  });
  /**
   * Solo en Detectada: la preparación la pasa a Preparada. Con una Lista, no mientras se vuelve a leer la
   * ficha (el botón saldría un momento); si la ficha sigue en Detectada (falló la recarga, o la API aún no
   * la pasa a Preparada), vuelve a salir
   */
  /**
   * Los documentos están aprobados y solo falta copiarlos: preparar otros o volver a analizar gastaría
   * para nada, el panel ya ofrece «Volver a copiarlos»
   */
  private readonly faltaCopiar = computed(() => {
    const p = this.preparacion();
    return p !== null && soloFaltaCopiar(p);
  });
  protected readonly verBotonPreparar = computed(() => {
    const ultima = this.ultimaPreparacion();
    return (
      this.candidatura()?.estado === 'Detectada' &&
      this.agentes.puedeLanzar() &&
      this.preparaciones.disponibles() &&
      !ultima?.activa &&
      (ultima?.estado !== 'Lista' || !this.cargando()) &&
      !this.faltaCopiar()
    );
  });
  private readonly analizando = computed(() => {
    const e = this.analisisActual();
    return e !== null && !esTerminal(e);
  });
  /** Por qué conviene esperar para preparar; mientras se analiza, el botón queda desactivado */
  protected readonly motivoNoPreparar = computed(() => {
    const sinEncaje =
      this.candidatura()?.encaje === 'SinValorar' && this.analisisActual()?.estado !== 'Ok';
    if (sinEncaje) {
      return 'Primero analiza el encaje; después podrás preparar el CV y la carta.';
    }
    return this.analizando() ? 'Espera a que acabe el análisis del encaje.' : null;
  });
  protected readonly prepararDesactivado = this.analizando;
  protected readonly bloqueClaude = computed(
    () =>
      this.puedeAnalizar() ||
      this.analisis() !== null ||
      this.verBotonPreparar() ||
      this.preparacion() !== null,
  );
  protected readonly resumenAnalisis = computed(() => {
    const e = this.analisisActual();
    return e?.estado === 'Ok' ? e.resumen : null;
  });
  /** Con la oferta cerrada no hay análisis: se propone descartarla, nunca se descarta sola */
  protected readonly proponerDescartar = computed(() => {
    const e = this.analisisActual();
    return (
      e?.estado === 'Ok' &&
      e.estadoOferta === 'Cerrada' &&
      (this.candidatura()?.estadosPosibles.includes('Descartada') ?? false)
    );
  });
  protected readonly verBotonAnalizar = computed(() => {
    const e = this.analisisActual();
    // En Error o Cancelada la tarjeta ya ofrece «Reintentar»
    const libre = e === null || (esTerminal(e) && !e.puedeReintentar);
    return this.puedeAnalizar() && libre && !this.proponerDescartar() && !this.faltaCopiar();
  });
  private readonly yaAnalizada = computed(
    () => this.candidatura()?.encaje !== 'SinValorar' || this.analisisActual()?.estado === 'Ok',
  );
  protected readonly textoAnalizar = computed(() =>
    this.yaAnalizada() ? 'Volver a analizar el encaje' : 'Analizar encaje con Claude',
  );
  protected readonly avisoGasto = AVISO_GASTO;
  protected readonly avisoGastoPreparar = AVISO_GASTO_PREPARAR;
  // Aparte del effect: volver a guardar la misma info no repite la consulta de la última
  private readonly segunInfo = computed(() => this.sistema.info()?.agentesDisponibles === true);
  // En la demo se ven sin poder lanzar nada (en Local va con los agentes)
  private readonly soloVerPreparaciones = computed(
    () => this.sistema.info()?.verPreparaciones === true && !this.segunInfo(),
  );

  protected readonly formularioNota = new FormGroup({
    texto: new FormControl('', {
      nonNullable: true,
      validators: [obligatorio, Validators.maxLength(MAXIMO_NOTA)],
    }),
  });
  // resetForm() (y no reset()) quita también el «enviado»: si no, sale «obligatorio» tras guardar
  private readonly directivaNota = viewChild(FormGroupDirective);
  protected readonly guardandoNota = signal(false);
  protected readonly mensajeError = mensajeError;
  protected readonly campoNota = CAMPO_NOTA;

  // Estado que se estaba enseñando, para saber cuándo cambia en esta misma ficha
  private estadoVisto: { id: number; estado: EstadoCandidatura } | null = null;
  // El próximo cambio de estado es un «Deshacer» del aviso: el foco vuelve a los botones de estado
  private enfocarAcciones = false;
  // El cambio de estado que ha pedido quien usa la ficha: cuando llegue, el foco puede seguirlo
  private cambioPedido: { id: number; destino: EstadoCandidatura } | null = null;
  // El botón de lanzar desaparece al salir la tarjeta: el foco pasa a ella y no cae en <body>
  private enfocarTarjeta = false;
  private siguienteVisto: HTMLElement | undefined;
  /** Con un 403 de otra visita se vuelve a preguntar una vez al entrar */
  private comprobadoAlEntrar = false;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.candidaturasService.cargarDetalle(id));
    });

    // Título de la pestaña con el puesto: ayuda a distinguir pestañas y lo lee el lector de pantalla
    effect(() => {
      const c = this.candidatura();
      if (c && c.id === this.id()) {
        this.titulo.setTitle(`${c.puesto} · ${c.empresa} · RadarEmpleo`);
      }
    });

    // Tras un cambio de estado, el botón pulsado desaparece y el foco caería en <body>: se lleva
    // al estado nuevo, que es lo que acaba de cambiar. Tras deshacerlo, al bloque «Cambiar estado»,
    // para seguir desde donde se estaba
    afterRenderEffect(() => {
      const c = this.candidatura();
      const visto = this.estadoVisto;
      this.estadoVisto = c ? { id: c.id, estado: c.estado } : null;
      if (c && visto?.id === c.id && visto.estado !== c.estado) {
        const acciones = this.enfocarAcciones ? this.bloqueAcciones() : undefined;
        const pedido =
          this.enfocarAcciones ||
          (this.cambioPedido?.id === c.id && this.cambioPedido.destino === c.estado);
        this.enfocarAcciones = false;
        this.cambioPedido = null;
        // Un cambio que llega solo (una preparación lista) no le quita el foco a quien escribe una nota;
        // si el foco se había perdido, se recoloca sin desplazar la página
        if (pedido) {
          (acciones ?? this.estadoActual())?.nativeElement.focus();
        } else if (this.focoSinSitio()) {
          this.estadoActual()?.nativeElement.focus({ preventScroll: true });
        }
      }
    });

    // «Añadir nota» en el aviso de un cambio de estado: foco en el campo de la nota, ya a la vista
    afterRenderEffect(() => {
      const pedida = this.cambioEstado.notaPedida();
      const campo = this.elementoNota()?.nativeElement;
      if (pedida === null || !campo || this.candidatura()?.id !== pedida) {
        return;
      }
      campo.focus({ preventScroll: true });
      // Sin animación: respeta a quien tiene reducido el movimiento (y jsdom no implementa scrollIntoView)
      campo.scrollIntoView?.({ block: 'center' });
      this.cambioEstado.notaAtendida();
    });

    // «Apuntar la entrevista» en el aviso de pasar a Entrevista: el diálogo de recordatorio, ya con ese
    // tipo, en cuanto la ficha de esa candidatura está cargada
    effect(() => {
      const pedida = this.cambioEstado.entrevistaPedida();
      const c = this.candidatura();
      if (pedida === null || c?.id !== pedida) {
        return;
      }
      untracked(() => {
        this.cambioEstado.entrevistaAtendida();
        this.accionesRecordatorio.nuevo('Entrevista', c).subscribe();
      });
    });

    // Al entrar (también directo o con F5) se retoma el análisis que siga en marcha; uno ya terminado
    // no se enseña
    this.sistema.cargarInfoSiFalta();
    effect(() => {
      const id = this.id();
      const segunInfo = this.segunInfo();
      const disponibles = this.agentes.disponibles();
      const soloVer = this.soloVerPreparaciones();
      untracked(() => {
        if (disponibles) {
          this.comprobadoAlEntrar = true;
          this.retomarAnalisis(id);
          this.retomarPreparacion(id);
        } else if (soloVer) {
          this.retomarPreparacion(id);
        } else if (segunInfo && !this.comprobadoAlEntrar) {
          this.comprobadoAlEntrar = true;
          this.agentes.cargarEstado();
        }
      });
    });

    effect(() => {
      const pendiente = this.avisarEncajeDe();
      const c = this.candidatura();
      if (pendiente === null || this.cargando()) {
        return;
      }
      untracked(() => {
        this.avisarEncajeDe.set(null);
        // Descartada o cerrada mientras Claude trabajaba: el análisis no se ha guardado y la tarjeta ya lo dice
        if (c?.id === pendiente.id && this.error() === null && !esEstadoFinal(c.estado)) {
          if (pendiente.paraPreparar && c.estado === 'Detectada') {
            this.avisos.exito('Encaje analizado. Ya puedes preparar el CV y la carta.', {
              texto: 'Preparar',
              alPulsar: () => {
                // Entre el aviso y el clic puede haber cambiado (otra pestaña, una preparación en marcha)
                if (
                  !this.destroyRef.destroyed &&
                  this.candidatura()?.id === c.id &&
                  this.verBotonPreparar()
                ) {
                  this.prepararCandidatura();
                }
              },
            });
            return;
          }
          const ahora = ETIQUETAS_ENCAJE[c.encaje];
          this.avisos.exito(
            c.encaje === pendiente.antes
              ? `Encaje sin cambios: ${ahora}.`
              : `Encaje actualizado: ${ETIQUETAS_ENCAJE[pendiente.antes]} → ${ahora}.`,
          );
        }
      });
    });

    this.preparaciones.terminada$
      .pipe(
        filter((p) => p.candidaturaId === this.id()),
        takeUntilDestroyed(),
      )
      .subscribe((p) => this.alTerminarPreparacion(p));

    // Lo siguiente que se puede hacer (volver a lanzar, descartar) recibe el foco solo si estaba en la
    // tarjeta (en su marco, que lo coge cuando desaparece su botón): a quien lee otra cosa no se le mueve
    afterRenderEffect(() => {
      const tarjeta = this.tarjetaAnalisis();
      const siguiente = (this.botonDescartarCerrada() ?? this.botonAnalizar())?.nativeElement;
      untracked(() => {
        if (this.enfocarTarjeta && tarjeta) {
          this.enfocarTarjeta = false;
          tarjeta.enfocar();
        }
        const nuevo = siguiente !== this.siguienteVisto;
        this.siguienteVisto = siguiente;
        const enTarjeta = this.documento.activeElement?.closest('app-estado-ejecucion') != null;
        if (tarjeta && siguiente && nuevo && enTarjeta) {
          siguiente.focus({ preventScroll: true });
        }
      });
    });
  }

  protected analizarEncaje(): void {
    const c = this.candidatura();
    if (!c || this.lanzandoAnalisis()) {
      return;
    }
    this.lanzandoAnalisis.set(true);
    this.agentes
      .lanzarAnalisis(c.id)
      .pipe(
        finalize(() => this.lanzandoAnalisis.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (e) => {
          // Si entretanto se ha ido a otra ficha, no hay tarjeta que enfocar
          this.enfocarTarjeta = e.candidaturaId === this.id();
          this._analisis.set(e);
        },
        error: (error: ErrorApi) => {
          this.prepararTrasAnalisis = null;
          this.avisos.error(error.mensaje);
        },
      });
  }

  /** También para `reintentada`: la tarjeta pasa a la nueva y la ficha la guarda como la suya */
  protected guardarAnalisis(e: EjecucionAgente): void {
    this._analisis.set(e);
  }

  protected alTerminarAnalisis(e: EjecucionAgente): void {
    this._analisis.set(e);
    if (e.estado !== 'Ok' || e.candidaturaId !== this.id()) {
      return;
    }
    const c = this.candidatura();
    if (e.estadoOferta === 'Cerrada') {
      this.avisos.exito(
        `La oferta de ${e.candidatura?.empresa ?? c?.empresa} ya no está publicada. ¿La descartas?`,
        {
          texto: 'Descartar',
          alPulsar: () => this.descartarCerrada(c),
        },
      );
      return;
    }
    const paraPreparar = this.prepararTrasAnalisis === e.candidaturaId;
    this.prepararTrasAnalisis = null;
    if (c?.id === e.candidaturaId) {
      this.avisarEncajeDe.set({ id: c.id, antes: c.encaje, paraPreparar });
    }
    this.candidaturasService.cargarDetalle(e.candidaturaId);
  }

  protected prepararCandidatura(): void {
    const c = this.candidatura();
    // Desactivado mientras se analiza (disabledInteractive sigue recibiendo el clic)
    if (!c || this.prepararDesactivado()) {
      return;
    }
    abrirDialogoPreparar(this.dialog, {
      candidaturaId: c.id,
      empresa: c.empresa,
      puesto: c.puesto,
      puedeAnalizar: this.verBotonAnalizar(),
      analizando: this.analizando(),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((resultado) => {
        if (c.id !== this.id()) {
          return;
        }
        if (resultado === 'analizar') {
          this.prepararTrasAnalisis = c.id;
          this.analizarEncaje();
        } else if (resultado === 'preparando') {
          // El botón ya no está: el foco, a la preparación que ocupa su sitio
          this.enfocarPanelPreparacion();
        } else if (this.focoSinSitio()) {
          // Abierto desde el aviso: el diálogo devuelve el foco a lo que lo tenía antes, que puede no existir
          this.enfocar(this.botonPreparar);
        }
      });
  }

  /**
   * Lista pasa la candidatura a Preparada con sus PDF: se vuelve a leer la ficha. Lista, ConFallos y Error
   * se quedan a la vista en el panel; una cancelada, no
   */
  private alTerminarPreparacion(p: Preparacion): void {
    if (p.estado === 'Cancelada') {
      // El panel desaparece: el foco no puede caer en <body>. Si no lo tenía (la ha cancelado otra
      // pestaña), solo se recoloca si ya se había perdido
      const teniaElFoco = this.panelPreparacion()?.tieneElFoco() ?? false;
      afterNextRender(
        () => {
          if (teniaElFoco || this.focoSinSitio()) {
            (this.botonPreparar() ?? this.estadoActual() ?? this.inicio())?.nativeElement.focus({
              preventScroll: true,
            });
          }
        },
        { injector: this.injector },
      );
    }
    const finRevision = this.preparaciones.finDeRevision(p);
    if (finRevision) {
      const texto = textoFinRevision(p, finRevision, this.candidatura()?.empresa ?? null);
      // Cancelada o fallida, vuelve como estaba: no hay nada que volver a leer. Sin fallos desde ConFallos,
      // los documentos se dejan en la semana y la ficha puede pasar a Preparada
      if (finRevision === 'lista') {
        this.avisos.exito(texto);
        this.candidaturasService.cargarDetalle(p.candidaturaId);
      } else if (finRevision === 'cancelada') {
        this.avisos.exito(texto);
      } else {
        this.avisos.neutroLargo(texto);
      }
    } else if (p.estado === 'Lista') {
      const texto = textoListaPara(p, this.candidatura()?.empresa ?? '');
      // Con algo que revisar a mano, tono neutro y largo: hay que leerlo antes de enviar
      if (hayQueRevisarAMano(p)) {
        this.avisos.neutroLargo(texto);
      } else {
        this.avisos.exito(texto);
      }
      this.candidaturasService.cargarDetalle(p.candidaturaId);
    } else if (p.estado === 'ConFallos' || soloFaltaCopiar(p)) {
      // Tono neutro: no ha fallado nada (hay que decidir qué hacer con lo que ha visto el revisor, o
      // volver a copiar unos documentos ya aprobados). Largo: hay que leerlo y decidir
      this.avisos.neutroLargo(textoEstadoPreparacion(p, null));
    } else if (p.estado === 'Error') {
      this.avisos.error(textoEstadoPreparacion(p, null));
    } else {
      // Cancelada: el panel desaparece y conviene decir por qué (el foco no se mueve por esto)
      this.avisos.exito('Preparación cancelada.');
    }
  }

  /**
   * El análisis usa el texto pegado: si se puede analizar, el aviso lo sugiere y lleva al botón (sin
   * lanzar nada, que gasta)
   */
  protected alGuardarTextoOferta(): void {
    if (!this.verBotonAnalizar()) {
      this.avisos.exito('Texto de la oferta guardado.');
      return;
    }
    this.avisos.exito(
      this.yaAnalizada()
        ? 'Texto de la oferta guardado. Vuelve a analizar el encaje para que lo tenga en cuenta.'
        : 'Texto de la oferta guardado. Ya puedes analizar el encaje.',
      { texto: 'Ir al análisis', alPulsar: () => this.irAlAnalisis() },
    );
  }

  /** El análisis no pudo leer la oferta: lleva al bloque del texto pegado con el campo abierto */
  protected pegarTextoOferta(): void {
    this.panelTextoOferta()?.pegarDesdeFuera();
  }

  protected irAlAnalisis(): void {
    const boton = this.destroyRef.destroyed ? undefined : this.botonAnalizar()?.nativeElement;
    // jsdom no implementa scrollIntoView
    boton?.scrollIntoView?.({ block: 'center' });
    boton?.focus({ preventScroll: true });
  }

  /** «Ya lo he corregido»: el PDF tiene otro hash y otra fecha, y el borrador del correo, otro resumen */
  protected alCorregirDocumento(): void {
    this.avisos.exito(TEXTO_DOCUMENTO_CORREGIDO);
    this.releerCandidaturaYCorreo();
  }

  /** Lo vuelve a leer todo: la candidatura se ha enviado o tiene un correo en marcha que la ficha no ve */
  protected releerCandidaturaYCorreo(): void {
    const id = this.id();
    this.candidaturasService.cargarDetalle(id);
    this.envios
      .cargarDeCandidatura(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ error: () => undefined });
  }

  /** Ha salido el correo: la candidatura ya está en Enviada (el aviso ya lo ha dado quien lo envió) */
  protected alEnviarse(): void {
    this.candidaturasService.cargarDetalle(this.id());
  }

  /** El foco no está en nada: cayó en <body>. El panel de la preparación cuida del suyo */
  private focoSinSitio(): boolean {
    const activo = this.documento.activeElement;
    return !activo || activo === this.documento.body;
  }

  protected alPerderAnalisis(id: number): void {
    this.perdidoId.set(id);
  }

  /** El diálogo de descartar con «Oferta cerrada» ya elegido: hay que confirmarlo en él */
  protected descartarCerrada(desdeAviso?: CandidaturaDetalle | null): void {
    // Desde el aviso puede estarse ya en otra ficha: se descarta aquella, con su estado de ahora si es esta
    const actual = this.candidatura();
    const c = desdeAviso && actual?.id !== desdeAviso.id ? desdeAviso : actual;
    if (c && !this.bloqueado()) {
      if (c.id === this.id()) {
        this.cambioPedido = { id: c.id, destino: 'Descartada' };
      }
      this.cambioEstado.mover(
        c,
        'Descartada',
        (resultado) => this.olvidarCambioSiNoSeHizo(resultado),
        // Deshacer desde el aviso estando en otra ficha no debe mover el foco de esta
        () => (this.enfocarAcciones = c.id === this.id()),
        'Cerrada',
      );
    }
  }

  /** La que siga en marcha se sigue y sale en lugar del botón de preparar */
  private retomarPreparacion(id: number): void {
    this.preparaciones
      .cargarDeCandidatura(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      // Sin la lista se puede pedir igual: un 409 retoma la que esté en marcha
      .subscribe({ error: () => undefined });
  }

  private retomarAnalisis(id: number): void {
    if (this.agentes.estado() === null && !this.agentes.cargandoEstado()) {
      this.agentes.cargarEstado();
    }
    this.agentes
      .ultimaDe('AnalizarEncaje', id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (e) => {
          if (e && !esTerminal(e) && this.id() === id && this.analisis() === null) {
            this._analisis.set(e);
          }
        },
        // Sin la última se puede lanzar igual: la API devuelve la que esté en marcha
        error: () => undefined,
      });
  }

  protected reintentar(): void {
    this.candidaturasService.cargarDetalle(this.id());
    // El botón desaparece y el foco caería en <body>
    this.inicio().nativeElement.focus({ preventScroll: true });
  }

  /** Con el correo ofrecido o a medias, «Marcar enviada» no es la acción principal (un solo lima) */
  private marcarEnviada(accion: AccionEstado): AccionEstado & { motivo?: string } {
    if (this.correoEnMarcha()) {
      return { ...accion, destacada: false, motivo: this.motivoNoMarcarEnviada() };
    }
    if (this.ofreceEnviarCorreo()) {
      return { ...accion, destacada: false, texto: 'Ya la envié por mi cuenta' };
    }
    return accion;
  }

  protected cambiarEstado(destino: EstadoCandidatura): void {
    if (destino === 'Enviada' && this.correoEnMarcha()) {
      return;
    }
    const c = this.candidatura();
    // Los botones siguen recibiendo clics mientras están bloqueados (disabledInteractive, para no
    // perder el foco) y, si la API ya ha respondido, el del paso siguiente sale bajo el mismo cursor
    if (c && !this.bloqueado()) {
      this.cambioPedido = { id: c.id, destino };
      this.cambioEstado.mover(
        c,
        destino,
        (resultado) => this.olvidarCambioSiNoSeHizo(resultado),
        () => (this.enfocarAcciones = true),
      );
    }
  }

  /** Cancelado en el diálogo o rechazado por la API: el estado no va a cambiar por esto */
  private olvidarCambioSiNoSeHizo(resultado: ResultadoMovimiento): void {
    if (resultado !== 'hecho') {
      this.cambioPedido = null;
    }
  }

  protected editar(): void {
    abrirDialogoCandidatura(this.dialog, this.candidatura()).subscribe();
  }

  protected borrar(): void {
    const c = this.candidatura();
    if (!c) {
      return;
    }
    confirmar(this.dialog, {
      titulo: 'Borrar candidatura',
      mensaje: `Se borrará «${c.puesto}» de ${c.empresa} con su historial, notas y recordatorios. No se puede deshacer.`,
      confirmar: 'Borrar',
    })
      .pipe(
        filter(Boolean),
        switchMap(() => this.candidaturasService.borrar(c.id)),
      )
      .subscribe({
        next: () => {
          this.avisos.exito('Candidatura borrada.');
          // Si ya se ha ido a otra página, no se le saca de ella
          if (!this.destroyRef.destroyed) {
            this.router.navigateByUrl('/tablero');
          }
        },
        error: (error: ErrorApi) => this.avisos.error(error.mensaje),
      });
  }

  /** También con Ctrl+Intro (o Cmd+Intro) desde el texto de la nota */
  protected anadirNota(evento?: Event): void {
    evento?.preventDefault();
    const c = this.candidatura();
    if (!c || this.guardandoNota()) {
      return;
    }
    if (this.formularioNota.invalid) {
      this.formularioNota.markAllAsTouched();
      return;
    }

    // Sin cancelar al destruirse: salir de la ficha no debe perder lo que ya se está guardando
    this.guardandoNota.set(true);
    this.candidaturasService
      .anadirNota(c.id, this.formularioNota.getRawValue().texto.trim())
      .subscribe({
        next: () => {
          this.guardandoNota.set(false);
          this.avisos.exito('Nota añadida.');
          if (!this.destroyRef.destroyed) {
            this.directivaNota()?.resetForm();
          }
        },
        error: (error: ErrorApi) => {
          this.guardandoNota.set(false);
          const sueltos = aplicarErroresServidor(this.formularioNota, error.errores);
          const sinCampo = Object.keys(error.errores).length === 0 || sueltos.length > 0;
          if (sinCampo || this.destroyRef.destroyed) {
            this.avisos.error(error.mensaje);
          }
        },
      });
  }

  protected borrarNota(nota: Nota): void {
    confirmar(this.dialog, {
      titulo: 'Borrar nota',
      mensaje: 'La nota se borrará y no se puede deshacer.',
      confirmar: 'Borrar',
    })
      .pipe(
        filter(Boolean),
        switchMap(() => this.candidaturasService.borrarNota(nota)),
      )
      .subscribe({
        next: () => {
          this.avisos.exito('Nota borrada.');
          this.enfocarHistorial();
        },
        error: (error: ErrorApi) => this.avisos.error(error.mensaje),
      });
  }

  protected anadirRecordatorio(): void {
    const c = this.candidatura();
    if (!c) {
      return;
    }
    this.accionesRecordatorio.nuevo(tipoInicialSegunEstado(c.estado), c).subscribe();
  }

  protected recordatorioHecho(recordatorio: Recordatorio): void {
    this.accionesRecordatorio.hecho(recordatorio);
  }

  protected recordatorioPendiente(recordatorio: Recordatorio): void {
    this.accionesRecordatorio.pendiente(recordatorio);
  }

  protected editarRecordatorio(recordatorio: Recordatorio): void {
    this.accionesRecordatorio.editar(recordatorio, this.candidatura()).subscribe();
  }

  protected borrarRecordatorio(recordatorio: Recordatorio): void {
    this.accionesRecordatorio.borrar(recordatorio, () => this.enfocar(this.tituloRecordatorios));
  }

  private enfocarHistorial(): void {
    this.enfocar(this.tituloHistorial);
  }

  private enfocarPanelPreparacion(): void {
    if (!this.destroyRef.destroyed) {
      afterNextRender(() => this.panelPreparacion()?.enfocar(), { injector: this.injector });
    }
  }

  /** El diálogo devuelve el foco al botón «Borrar», que desaparece con lo borrado: caería en <body> */
  private enfocar(titulo: () => ElementRef<HTMLElement> | undefined): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    afterNextRender(() => titulo()?.nativeElement.focus({ preventScroll: true }), {
      injector: this.injector,
    });
  }
}
