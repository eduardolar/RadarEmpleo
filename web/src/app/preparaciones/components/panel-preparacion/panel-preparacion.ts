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
  linkedSignal,
  output,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { NgTemplateOutlet } from '@angular/common';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { fromEvent, Observable } from 'rxjs';
import {
  INTERVALO_RELOJ_MS,
  PAUSA_CANCELAR_MS,
} from '../../../agentes/components/estado-ejecucion/estado-ejecucion';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { TIPO_DOCUMENTO_CON_ARTICULO } from '../../../documentos/utils/nombre-legible';
import { urlArchivo } from '../../../documentos/utils/url-archivo';
import { confirmar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { senalEscritorio } from '../../../shared/utils/pantalla';
import {
  DocumentoCorregible,
  EstadoPreparacion,
  Preparacion,
} from '../../interfaces/preparacion.interface';
import { PreparacionesService } from '../../services/preparaciones.service';
import {
  documentosDe,
  errorCorregidoSeExplicaSolo,
  ETIQUETA_ESTADO_PREPARACION,
  etiquetaListaConAvisos,
  fraseRevisarAMano,
  hayQueRevisarAMano,
  pdfsConAvisos,
  relojPreparacion,
  soloFaltaCopiar,
  TEXTO_DURACION_PREPARACION,
  TEXTO_GASTO_PEDIR_REVISION,
  TEXTO_PERDIDA_PREPARACION,
  textoAvisoRevision,
  textoRevisarAMano,
  TEXTO_SIN_USAR_IGUALMENTE,
  textoErrorCorregido,
  textoErrorPreparacion,
  textoErrorVolverARevisar,
  CODIGOS_REVISION_DESCARTADA,
  textoGastoReintentar,
  textoEstadoPreparacion,
  textoLista,
  textoReintentar,
  textoSiguientePaso,
  textoVuelta,
  tituloRevisarAMano,
  PasoEnvio,
} from '../../utils/textos-preparacion';

type Accion =
  | 'cancelar'
  | 'reintentar'
  | 'usar-igualmente'
  | 'volver-a-revisar'
  | `corregir-${DocumentoCorregible}`;

const DEL_DOCUMENTO: Record<DocumentoCorregible, string> = { CV: 'del CV', Carta: 'de la carta' };

const NO_SE_HA_PODIDO: Record<Accion, (p: Preparacion) => string> = {
  cancelar: () => 'No se ha podido cancelar',
  reintentar: (p) =>
    soloFaltaCopiar(p)
      ? 'No se ha podido volver a copiar los documentos'
      : 'No se ha podido reintentar',
  'usar-igualmente': () => 'No se ha podido dejarla así',
  'volver-a-revisar': () => 'No se ha podido pedir otra revisión',
  'corregir-CV': () => `No se ha podido sacar el PDF ${DEL_DOCUMENTO.CV}`,
  'corregir-Carta': () => `No se ha podido sacar el PDF ${DEL_DOCUMENTO.Carta}`,
};

/**
 * Con estos 409 de «Ya lo he corregido» la ficha ya no está como se ve (se ha enviado, hay un correo en marcha o el
 * documento ha cambiado): se vuelve a leer
 */
const CODIGOS_CANDIDATURA_CAMBIADA = ['YaEnviada', 'EnvioActivo', 'PreparacionCambiada'];

/**
 * Con estos 409 de «Volver a revisar» la ficha puede no estar como se ve (hay un envío o la candidatura ha cambiado de
 * estado en otra pestaña): se vuelve a leer
 */
const CODIGOS_NO_REVISABLE = ['EnvioActivo', 'PreparacionNoRevisable'];

/** El color acompaña siempre al texto de la insignia */
const COLOR_INSIGNIA: Record<EstadoPreparacion, string> = {
  EnCola: 'bg-surface-container-high text-on-surface',
  Redactando: 'bg-surface-container-high text-on-surface',
  Revisando: 'bg-surface-container-high text-on-surface',
  Corrigiendo: 'bg-surface-container-high text-on-surface',
  Lista: 'bg-ok-suave text-on-ok',
  ConFallos: 'bg-humo-suave text-on-surface',
  Error: 'bg-error/8 text-error',
  Cancelada: 'bg-surface-container-high text-on-surface',
};

const PASOS = ['Redactando', 'Revisando', 'Corrigiendo'] as const;

/** Lo que hace cada paso, en infinitivo: los estados ya salen en la frase de arriba */
const TEXTO_PASO: Record<(typeof PASOS)[number], string> = {
  Redactando: 'Redactar',
  Revisando: 'Revisar',
  Corrigiendo: 'Corregir (si hace falta)',
};

export type SituacionPaso = 'hecho' | 'actual' | 'pendiente';

/**
 * La preparación de la ficha: mientras trabaja, sus pasos y «Cancelar»; al acabar, los PDF y lo que ha
 * cambiado (Lista), los fallos con «Corregir otra vez» y «Quedármela así» (ConFallos) o
 * el motivo y «Reintentar» (Error). Si la API ya no la encuentra (`perdida`), lo dice. Pinta la versión
 * de la entrada: la ficha le pasa la del servicio, que ya la sigue.
 *
 * El foco: si el botón que lo tiene desaparece al cambiar de estado, vuelve al marco del panel; nunca se
 * lo quita a quien está en otra parte de la ficha
 */
@Component({
  imports: [MatButtonModule, MatProgressBarModule, NgTemplateOutlet],
  selector: 'app-panel-preparacion',
  templateUrl: './panel-preparacion.html',
  host: { class: 'block', '(focusin)': 'focoDentro = true', '(focusout)': 'alSalirFoco($event)' },
})
export class PanelPreparacion {
  private readonly preparaciones = inject(PreparacionesService);
  private readonly sistema = inject(SistemaService);
  private readonly dialog = inject(MatDialog);
  private readonly documento = inject(DOCUMENT);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly marco = viewChild.required<ElementRef<HTMLElement>>('marco');
  private readonly parrafoErrorCorregir = viewChild<ElementRef<HTMLElement>>('errorCorregir');

  readonly preparacion = input.required<Preparacion>();
  /** La API ya no la encuentra: se dice en vez de quitar el panel sin más */
  readonly perdida = input(false);
  /** Para los nombres accesibles y la confirmación */
  readonly empresa = input.required<string>();
  /**
   * Donde «Cancelar» sale justo donde estaba el botón pulsado («Preparar», «Reintentar»): durante un
   * momento no hace caso, y un doble toque no abre la confirmación (como la tarjeta de los análisis)
   */
  readonly protegerDobleToque = input(false);
  /** Qué decir del envío en el «siguiente paso» de una Lista (lo sabe la ficha) */
  readonly pasoEnvio = input<PasoEnvio>('otro');

  /** «Ya lo he corregido» ha salido bien: la ficha avisa y vuelve a leer sus documentos */
  readonly documentoCorregido = output<void>();
  /** Un 409 dice que ya se ha enviado o hay un correo en marcha: la ficha tiene que volver a leerse */
  readonly candidaturaCambiada = output<void>();

  /**
   * Con un computed: linkedSignal se recalcula cada vez que cambia lo que lee su `source` (llega otro
   * objeto con el mismo id al refrescar), no solo cuando cambia el valor
   */
  private readonly idPreparacion = computed(() => this.preparacion().id);
  /** Al pasar a otra preparación, la respuesta de lo que estaba en vuelo ya no cuenta */
  private readonly enVuelo = linkedSignal<number, Accion | null>({
    source: this.idPreparacion,
    computation: () => null,
  });
  protected readonly ocupada = computed(() => this.enVuelo() !== null);
  /** El id y si trabaja: el error de una acción se revisa al empezar o acabar de trabajar */
  private readonly idYActividad = computed(
    () => `${this.preparacion().id}:${this.preparacion().activa}`,
  );
  /**
   * Un fallo de red o un tope dejan de valer cuando la preparación empieza o acaba de trabajar. Un 409
   * no se borra: con «ya había terminado» el cambio que trae el refresco es justo lo que explica
   */
  private readonly fallo = linkedSignal<
    { id: string; preparacion: number },
    { texto: string; conflicto: boolean; corregir: boolean; accion: Accion } | null
  >({
    source: () => ({ id: this.idYActividad(), preparacion: this.idPreparacion() }),
    computation: (actual, previo) =>
      previo?.value?.conflicto && previo.source.preparacion === actual.preparacion
        ? previo.value
        : null,
  });
  /**
   * El error de «Ya lo he corregido» va junto a sus botones, en el bloque de lo que hay que revisar a mano; si el bloque
   * ya no está (el refresco lo ha quitado), abajo como los demás
   */
  protected readonly errorCorregir = computed(() => {
    const fallo = this.fallo();
    return fallo?.corregir && this.lista() && this.revisarAMano().length > 0 ? fallo.texto : null;
  });
  /** El de «Pedir otra revisión» en una Lista, junto a su línea de gasto: abajo quedaría lejos del botón */
  protected readonly errorPedirRevision = computed(() => {
    const fallo = this.fallo();
    return fallo?.accion === 'volver-a-revisar' && this.lista() ? fallo.texto : null;
  });
  protected readonly errorAccion = computed(() =>
    this.errorCorregir() === null && this.errorPedirRevision() === null
      ? (this.fallo()?.texto ?? null)
      : null,
  );

  protected readonly titulo = computed(() => {
    const p = this.preparacion();
    // Revisando otra vez ya lo dicen la frase y los pasos: el título sigue siendo el de la preparación
    if (p.activa && !this.perdida() && !p.revisandoOtraVez) {
      return `Preparando ${documentosDe(p)}`;
    }
    return p.conCarta ? 'Preparación del CV y la carta' : 'Preparación del CV';
  });
  protected readonly nombre = computed(() => `${this.titulo()} · ${this.empresa()}`);

  protected readonly etiqueta = computed(() => {
    if (this.perdida()) {
      return 'No se encuentra';
    }
    const p = this.preparacion();
    if (soloFaltaCopiar(p)) {
      return 'Falta copiarlos';
    }
    return p.estado === 'Lista' && hayQueRevisarAMano(p)
      ? etiquetaListaConAvisos(p)
      : ETIQUETA_ESTADO_PREPARACION[p.estado];
  });
  protected readonly colorInsignia = computed(() => {
    const p = this.preparacion();
    if (this.perdida() || soloFaltaCopiar(p)) {
      return COLOR_INSIGNIA.Cancelada;
    }
    // Con algo que revisar a mano no se enseña en verde: no está lista para enviar sin más. El tema no tiene un tono de
    // aviso aparte, así que va con el de «Con fallos»
    return p.estado === 'Lista' && hayQueRevisarAMano(p)
      ? COLOR_INSIGNIA.ConFallos
      : COLOR_INSIGNIA[p.estado];
  });

  /** Lo que se anuncia: sin el reloj, para que el lector de pantalla no lo repita cada segundo */
  protected readonly anuncio = computed(() => {
    const p = this.preparacion();
    if (this.perdida()) {
      return TEXTO_PERDIDA_PREPARACION;
    }
    return p.estado === 'Lista' && !p.aceptadaPorEduardo
      ? textoLista(p)
      : textoEstadoPreparacion(p, null);
  });

  protected readonly trabajando = computed(() => this.preparacion().activa && !this.perdida());
  /**
   * La frase solo se anuncia mientras trabaja o si se pierde: al terminar (Lista, ConFallos, Error) ya lo
   * anuncia el aviso de la ficha, y se oiría dos veces
   */
  protected readonly anunciar = computed(() => this.trabajando() || this.perdida());

  protected readonly pasos = computed(() => {
    const p = this.preparacion();
    const vuelta = textoVuelta(p);
    // Revisar otra vez no corrige sola: el paso de corregir no se enseña
    const pasos = p.revisandoOtraVez ? PASOS.filter((paso) => paso !== 'Corrigiendo') : PASOS;
    const actual = pasos.findIndex((paso) => paso === p.estado);
    return pasos.map((paso, i) => {
      // Corrigiendo se repite: tras la primera corrección ya cuenta como hecho aunque se vuelva a revisar
      const situacion: SituacionPaso =
        i === actual
          ? 'actual'
          : (actual > i && actual >= 0) || (paso === 'Corrigiendo' && p.vuelta > 0)
            ? 'hecho'
            : 'pendiente';
      const texto =
        paso === 'Corrigiendo' && vuelta
          ? `Corregir (${vuelta})`
          : paso === 'Revisando' && p.revisandoOtraVez
            ? 'Revisar otra vez'
            : TEXTO_PASO[paso];
      return { paso, texto, situacion };
    });
  });

  private readonly ahora = signal(new Date());
  private readonly visible = signal(true);
  private readonly hayReloj = computed(
    () => this.trabajando() && relojPreparacion(this.preparacion(), new Date()) !== null,
  );
  protected readonly reloj = computed(() =>
    this.hayReloj() ? relojPreparacion(this.preparacion(), this.ahora()) : null,
  );

  /** Los fallos: en ConFallos y en una Lista que diste por buena (siguen ahí) */
  protected readonly tituloFallos = computed(() => {
    const p = this.preparacion();
    if (this.perdida() || p.fallos.length === 0) {
      return null;
    }
    if (p.estado === 'Lista' && p.aceptadaPorEduardo) {
      return 'Los fallos que diste por buenos';
    }
    if (p.estado !== 'ConFallos') {
      return null;
    }
    return p.fallosDeReglas
      ? 'Lo que no cumple las reglas de la app'
      : 'Lo que ha visto el revisor';
  });
  protected readonly tipoDocumento = TIPO_DOCUMENTO_CON_ARTICULO;

  protected readonly lista = computed(
    () => !this.perdida() && this.preparacion().estado === 'Lista',
  );
  protected readonly conFallos = computed(
    () => !this.perdida() && this.preparacion().estado === 'ConFallos',
  );
  private readonly esEscritorio = senalEscritorio();
  /** El móvil no abre los PDF (D7 de la F12): un enlace no lleva su token y daría error */
  private readonly desdeElPc = computed(() => this.sistema.info()?.desdeElPc !== false);
  private readonly pdfsEnSuSitio = computed(() =>
    this.preparacion().documentos.filter((d) => d.extension === 'pdf' && d.encontrado),
  );
  /**
   * Los PDF que siguen en su sitio: los de la Lista o, con fallos, el borrador si la API lo da. Como en
   * «CV y carta», solo en escritorio y desde el PC: en el móvil no se ofrece abrirlos
   */
  protected readonly pdfs = computed(() => {
    if ((!this.lista() && !this.conFallos()) || !this.esEscritorio() || !this.desdeElPc()) {
      return [];
    }
    const borrador = this.conFallos();
    return this.pdfsEnSuSitio().map((d) => ({
      id: d.id,
      url: urlArchivo(d.id),
      texto: borrador
        ? `Abrir el borrador ${d.tipo === 'Carta' ? 'de la carta' : 'del CV'}`
        : `Abrir ${TIPO_DOCUMENTO_CON_ARTICULO[d.tipo]}`,
    }));
  });
  protected readonly siguientePaso = computed(() =>
    textoSiguientePaso(this.preparacion(), this.pasoEnvio()),
  );
  /** Hay PDF en la ficha pero ninguno sigue en su sitio */
  protected readonly pdfsNoEncontrados = computed(
    () =>
      this.lista() &&
      this.pdfsEnSuSitio().length === 0 &&
      this.preparacion().documentos.some((d) => d.extension === 'pdf' && !d.encontrado),
  );
  /**
   * Lo que el revisor ha visto en lo que la app no cambia: en una Lista (arriba) y con fallos (detrás de ellos, por si
   * se la queda así), y siempre a la vista, porque hay que arreglarlo a mano antes de enviar
   */
  protected readonly revisarAMano = computed(() =>
    this.lista() || this.conFallos() ? this.preparacion().revisarAMano.map(fraseRevisarAMano) : [],
  );
  protected readonly tituloRevisarAMano = computed(() =>
    tituloRevisarAMano(this.preparacion(), this.pasoEnvio()),
  );
  protected readonly textoRevisarAMano = computed(() =>
    textoRevisarAMano(
      this.preparacion(),
      this.pasoEnvio(),
      this.corregibles().length > 0,
      this.lista() && !this.preparaciones.disponibles(),
    ),
  );
  /**
   * «Ya lo he corregido», uno por documento con algo que revisar a mano (los dos si un aviso no dice de cuál), con el
   * PDF que se ve: su `fechaAlta` le dice a la API qué versión se ha corregido. Solo en una Lista sin enviar
   */
  protected readonly corregibles = computed(() => {
    const p = this.preparacion();
    if (!this.lista() || this.pasoEnvio() === 'hecho' || !this.operable()) {
      return [];
    }
    return pdfsConAvisos(p).map(({ tipo, fechaAlta }) => ({
      tipo,
      fechaAlta,
      nombre: TIPO_DOCUMENTO_CON_ARTICULO[tipo],
      sacando: `Sacando el PDF ${DEL_DOCUMENTO[tipo]} (unos segundos)…`,
    }));
  });
  /** El documento que se está convirtiendo (puede tardar: usa Word), para su «Sacando el PDF…» */
  protected readonly corrigiendo = computed((): DocumentoCorregible | null => {
    const accion = this.enVuelo();
    return accion === 'corregir-CV' ? 'CV' : accion === 'corregir-Carta' ? 'Carta' : null;
  });
  protected readonly textoCorrigiendo = computed(() => {
    const tipo = this.corrigiendo();
    return tipo ? `Sacando el PDF ${DEL_DOCUMENTO[tipo]} (unos segundos)…` : '';
  });
  protected readonly secciones = computed(() => {
    const p = this.preparacion();
    // Las dudas primero: son lo único que pide algo antes de enviar
    return [
      { titulo: 'Dudas para ti', frases: p.dudas },
      { titulo: 'Lo que ha cambiado', frases: p.cambios },
      { titulo: 'Qué decir en la entrevista', frases: p.puentes },
      { titulo: 'Sugerencias del revisor', frases: p.sugerencias },
    ].filter((seccion) => seccion.frases.length > 0);
  });

  // Sin agentes disponibles el servicio no manda nada: el botón no haría nada
  private readonly operable = computed(() => !this.perdida() && this.preparaciones.disponibles());
  protected readonly puedeCancelar = computed(
    () => this.operable() && this.preparacion().puedeCancelar,
  );
  protected readonly puedeReintentar = computed(
    () => this.operable() && this.preparacion().puedeReintentar,
  );
  protected readonly textoReintentar = computed(() => textoReintentar(this.preparacion()));
  protected readonly puedeUsarIgualmente = computed(
    () => this.operable() && this.preparacion().puedeUsarIgualmente,
  );
  protected readonly usarIgualmenteDisponible = this.preparaciones.usarIgualmenteDisponible;
  protected readonly textoSinUsarIgualmente = TEXTO_SIN_USAR_IGUALMENTE;
  protected readonly gastoReintentar = computed(() =>
    textoGastoReintentar(
      this.preparacion(),
      this.puedeUsarIgualmente() && this.usarIgualmenteDisponible(),
      this.conFallos() && this.puedeVolverARevisar(),
    ),
  );
  /**
   * «Volver a revisar», solo si la API dice que se puede. Ya enviada o con el correo en marcha la API daría 409: no se
   * ofrece
   */
  /**
   * Un 409 de tope o de documentos que faltan dice que volver a pedirla no servirá: el botón se quita (el mensaje se
   * queda). Vale para esta preparación
   */
  private readonly revisionDescartada = linkedSignal({
    source: this.idPreparacion,
    computation: () => false,
  });
  protected readonly puedeVolverARevisar = computed(
    () =>
      this.operable() &&
      !this.revisionDescartada() &&
      (this.lista() || this.conFallos()) &&
      this.preparacion().puedeVolverARevisar &&
      this.pasoEnvio() !== 'hecho',
  );
  protected readonly textoGastoVolverARevisar = TEXTO_GASTO_PEDIR_REVISION;
  /**
   * Por qué no salió la última «Pedir otra revisión»: en reposo, también en solo lectura (sin agentes: el móvil, la
   * demo). Ya enviada no viene a cuento
   */
  protected readonly avisoRevision = computed(() =>
    (this.lista() || this.conFallos()) && this.pasoEnvio() !== 'hecho'
      ? textoAvisoRevision(this.preparacion())
      : null,
  );
  protected readonly textoDuracion = TEXTO_DURACION_PREPARACION;

  /** El foco está en el panel: si el botón pulsado desaparece, vuelve al marco y no a <body> */
  protected focoDentro = false;
  private enPausaCancelar = false;

  constructor() {
    this.visible.set(this.documento.visibilityState !== 'hidden');
    fromEvent(this.documento, 'visibilitychange')
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.visible.set(this.documento.visibilityState !== 'hidden'));

    // Un reloj de 1 s solo mientras trabaja en un paso y la pestaña está a la vista
    effect((alLimpiar) => {
      if (!this.hayReloj() || !this.visible()) {
        return;
      }
      untracked(() => this.ahora.set(new Date()));
      const reloj = setInterval(() => this.ahora.set(new Date()), INTERVALO_RELOJ_MS);
      alLimpiar(() => clearInterval(reloj));
    });

    // Cada vez que sale «Cancelar» (al montarse trabajando o al volver a trabajar tras reintentar)
    effect((alLimpiar) => {
      if (!this.puedeCancelar() || !this.protegerDobleToque()) {
        return;
      }
      this.enPausaCancelar = true;
      const pausa = setTimeout(() => (this.enPausaCancelar = false), PAUSA_CANCELAR_MS);
      alLimpiar(() => clearTimeout(pausa));
    });

    afterRenderEffect(() => {
      this.preparacion();
      this.perdida();
      this.ocupada();
      this.operable();
      this.usarIgualmenteDisponible();
      this.pasoEnvio();
      this.puedeVolverARevisar();
      const activo = this.documento.activeElement;
      if (this.focoDentro && (activo === null || activo === this.documento.body)) {
        this.marco().nativeElement.focus({ preventScroll: true });
      }
    });

    // En el móvil el botón puede estar justo encima de la barra inferior y el error saldría debajo: se trae a la
    // vista (el scroll-padding-bottom de styles.css descuenta la barra). Sin animación, por quien reduce el
    // movimiento; jsdom no implementa scrollIntoView
    afterRenderEffect(() => {
      this.errorCorregir();
      this.parrafoErrorCorregir()?.nativeElement.scrollIntoView?.({ block: 'nearest' });
    });
  }

  /** Para la ficha, cuando el panel ocupa el sitio del botón pulsado */
  enfocar(): void {
    this.marco().nativeElement.focus();
  }

  tieneElFoco(): boolean {
    return this.elemento.nativeElement.contains(this.documento.activeElement);
  }

  protected alSalirFoco(evento: FocusEvent): void {
    const destino = evento.relatedTarget as Node | null;
    if (destino !== null) {
      this.focoDentro = this.elemento.nativeElement.contains(destino);
      return;
    }
    // Sin destino es un clic en otra parte o el botón que se va del DOM: solo en el primer caso sigue
    // conectado (como en la tarjeta de los agentes)
    const origen = evento.target as Node;
    queueMicrotask(() => {
      if (origen.isConnected) {
        this.focoDentro = false;
      }
    });
  }

  protected cancelar(): void {
    if (this.ocupada() || this.enPausaCancelar) {
      return;
    }
    const p = this.preparacion();
    confirmar(
      this.dialog,
      p.revisandoOtraVez
        ? {
            titulo: 'Cancelar la revisión',
            mensaje: `Claude dejará de revisar ${documentosDe(p)} para ${this.empresa()}; todo seguirá como estaba. Lo ya gastado de tu tope de hoy no se recupera.`,
            confirmar: 'Cancelar la revisión',
            cancelar: 'Seguir revisando',
          }
        : {
            titulo: 'Cancelar la preparación',
            mensaje: `Claude dejará de preparar ${documentosDe(p)} para ${this.empresa()}. Lo que ya ha gastado de tu tope de hoy no se recupera.`,
            confirmar: 'Cancelar la preparación',
            cancelar: 'Seguir preparando',
          },
    )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((si) => {
        // Con la confirmación abierta ha podido terminar (el seguimiento sigue): cancelar daría un 409
        if (si && this.puedeCancelar()) {
          this.ejecutar('cancelar', (actual) => this.preparaciones.cancelar(actual));
          return;
        }
        // El diálogo devuelve el foco a «Cancelar», que puede ya no estar
        afterNextRender(
          () => {
            if (this.documento.activeElement === this.documento.body) {
              this.marco().nativeElement.focus({ preventScroll: true });
            }
          },
          { injector: this.injector },
        );
      });
  }

  protected reintentar(): void {
    this.ejecutar('reintentar', (p) => this.preparaciones.reintentar(p));
  }

  protected usarIgualmente(): void {
    this.ejecutar('usar-igualmente', (p) => this.preparaciones.usarIgualmente(p));
  }

  protected volverARevisar(): void {
    this.ejecutar('volver-a-revisar', (p) => this.preparaciones.volverARevisar(p));
  }

  protected corregir(documento: { tipo: DocumentoCorregible; fechaAlta: string }): void {
    this.ejecutar(
      `corregir-${documento.tipo}`,
      (p) => this.preparaciones.corregirDocumento(p, documento),
      () => this.documentoCorregido.emit(),
    );
  }

  private ejecutar(
    accion: Accion,
    pedir: (p: Preparacion) => Observable<Preparacion>,
    alAcabar?: () => void,
  ): void {
    // disabledInteractive deja pasar el clic mientras responde: aquí se para
    if (this.enVuelo() !== null) {
      return;
    }
    const id = this.preparacion().id;
    const vigente = () => this.preparacion().id === id;
    const corregir = accion === 'corregir-CV' || accion === 'corregir-Carta';
    this.enVuelo.set(accion);
    this.fallo.set(null);
    // La versión de ahora, no la de antes de la confirmación: el servicio ve si una respuesta es vieja
    pedir(this.preparacion())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        error: (error: ErrorApi) => {
          if (!vigente()) {
            return;
          }
          this.enVuelo.set(null);
          // Con un 404 el servicio la vuelve a pedir: si se ha perdido, el panel lo dice (y este error no
          // se enseña); si sigue ahí, en «usar-igualmente» es que la API aún no lo tiene
          const noSeHaPodido = NO_SE_HA_PODIDO[accion](this.preparacion());
          if (error.estado === 404) {
            if (accion !== 'usar-igualmente') {
              this.fallo.set({
                texto: `${noSeHaPodido}. Vuelve a probar en un momento.`,
                conflicto: false,
                corregir,
                accion,
              });
            }
          } else {
            const explicacion = corregir
              ? textoErrorCorregido(error)
              : accion === 'volver-a-revisar'
                ? textoErrorVolverARevisar(error)
                : textoErrorPreparacion(error);
            this.fallo.set({
              texto:
                corregir && errorCorregidoSeExplicaSolo(error)
                  ? explicacion
                  : `${noSeHaPodido}. ${explicacion}`,
              conflicto: error.estado === 409,
              corregir,
              accion,
            });
            if (
              accion === 'volver-a-revisar' &&
              error.estado === 409 &&
              CODIGOS_REVISION_DESCARTADA.includes(error.codigo ?? '')
            ) {
              this.revisionDescartada.set(true);
            }
            const cambiada = corregir
              ? CODIGOS_CANDIDATURA_CAMBIADA
              : accion === 'volver-a-revisar'
                ? CODIGOS_NO_REVISABLE
                : [];
            if (error.estado === 409 && cambiada.includes(error.codigo ?? '')) {
              this.candidaturaCambiada.emit();
            }
          }
        },
        next: () => {
          if (vigente()) {
            alAcabar?.();
          }
        },
        complete: () => {
          if (vigente()) {
            this.enVuelo.set(null);
          }
        },
      });
  }
}
