import {
  afterRenderEffect,
  Component,
  computed,
  DestroyRef,
  DOCUMENT,
  effect,
  ElementRef,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { filter, Observable, switchMap } from 'rxjs';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { confirmar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { cuentaAtras } from '../../../shared/utils/cuenta-atras';
import { horaMadrid } from '../../../shared/utils/fechas-madrid';
import { EstadoCorreo } from '../../interfaces/estado-correo.interface';
import { CorreoService, MARGEN_TRAS_CADUCAR_MS } from '../../services/correo.service';
import {
  describirCorreo,
  DIRECCION_MICROSOFT,
  direccionVisible,
  PASOS_CONECTAR,
  TEXTO_MODO_PRUEBA,
  TEXTO_PRIVACIDAD,
  TEXTO_SOLO_DESDE_EL_PC,
  urlMicrosoft,
} from '../../utils/textos-correo';

const INTERVALO_RELOJ_MS = 1000;

/**
 * Bloque «Correo» de Ajustes: conectar la cuenta de Microsoft con un código, ver con qué cuenta está
 * conectada y desconectarla. Los botones salen de los `puede…` de la API (desde el móvil, ninguno)
 */
@Component({
  imports: [MatButtonModule],
  selector: 'app-bloque-correo',
  templateUrl: './bloque-correo.html',
})
export class BloqueCorreo {
  private readonly correo = inject(CorreoService);
  private readonly sistema = inject(SistemaService);
  private readonly dialog = inject(MatDialog);
  private readonly documento = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly estado = this.correo.estado;
  protected readonly cargando = this.correo.cargando;
  protected readonly errorCarga = this.correo.errorCarga;
  protected readonly rechazado = this.correo.rechazado;
  protected readonly operando = this.correo.operando;

  protected readonly demo = this.sistema.demo;
  protected readonly desdeElPc = computed(() => this.sistema.info()?.desdeElPc !== false);

  protected readonly descripcion = computed(() => {
    const estado = this.estado();
    if (!estado) {
      return null;
    }
    return this.codigoCaducado()
      ? { etiqueta: 'El código ha caducado', explicacion: null }
      : describirCorreo(estado);
  });

  protected readonly modoPrueba = computed(() => {
    const estado = this.estado();
    return estado?.estado === 'Conectado' && estado.soloACuentaConectada ? TEXTO_MODO_PRUEBA : null;
  });

  protected readonly textoSoloPc = TEXTO_SOLO_DESDE_EL_PC;
  protected readonly pasos = PASOS_CONECTAR;
  protected readonly textoPrivacidad = TEXTO_PRIVACIDAD;
  protected readonly direccionMicrosoft = DIRECCION_MICROSOFT;

  /**
   * Lo que hay que escribir en Microsoft, solo mientras se conecta desde el PC. Si la dirección que
   * manda la API no es de Microsoft, no se abre ni se enlaza: se dice a dónde ir
   */
  protected readonly codigo = computed(() => {
    const estado = this.estado();
    if (estado?.estado !== 'Conectando' || estado.codigo === null) {
      return null;
    }
    const url = urlMicrosoft(estado.url);
    return {
      codigo: estado.codigo,
      url,
      direccion: url ? direccionVisible(url) : DIRECCION_MICROSOFT,
    };
  });

  private readonly expiraMs = computed(() => {
    const estado = this.estado();
    return estado?.estado === 'Conectando' && estado.expiraEn !== null
      ? Date.parse(estado.expiraEn)
      : null;
  });

  private readonly ahora = signal(Date.now());

  protected readonly caducidad = computed(() => {
    const expira = this.expiraMs();
    if (expira === null) {
      return null;
    }
    const quedan = expira - this.ahora();
    return {
      hora: horaMadrid(new Date(expira)),
      quedan: cuentaAtras(quedan),
      caducado: quedan <= 0,
      // El sondeo ya no pregunta más: la pantalla no puede saber si se escribió
      sinComprobar: quedan <= -MARGEN_TRAS_CADUCAR_MS,
    };
  });

  /** Un booleano aparte: lo demás no se recalcula con cada tic del reloj */
  protected readonly codigoCaducado = computed(() => this.caducidad()?.caducado === true);

  /** Mensaje del último intento de conectar, cancelar o desconectar que falló */
  protected readonly errorOperacion = signal<string | null>(null);
  protected readonly copiado = signal<string | null>(null);

  private readonly titulo = viewChild.required<ElementRef<HTMLElement>>('titulo');
  private readonly botonCodigo = viewChild('botonCodigo', { read: ElementRef<HTMLElement> });
  /** El foco estaba en el bloque (también si estaba en un botón que ya no existe) */
  private focoDentro = false;
  /** Lo que enseña el bloque: undefined hasta el primer pintado */
  private vistaPintada: string | undefined;
  private readonly vista = computed(() => {
    if (this.rechazado()) {
      return 'rechazado';
    }
    if (this.codigoCaducado()) {
      return 'CodigoCaducado';
    }
    return this.estado()?.estado ?? (this.errorCarga() ? 'error' : 'comprobando');
  });

  constructor() {
    // En la demo no hay correo que conectar: ni se pregunta
    if (!this.demo()) {
      const dejarDeSeguir = this.correo.seguir();
      this.destroyRef.onDestroy(dejarDeSeguir);
    }

    // Un reloj de 1 s solo mientras hay un código que caduca
    effect((alLimpiar) => {
      if (this.expiraMs() === null) {
        return;
      }
      untracked(() => this.ahora.set(Date.now()));
      const reloj = setInterval(() => this.ahora.set(Date.now()), INTERVALO_RELOJ_MS);
      alLimpiar(() => clearInterval(reloj));
    });

    // Al cambiar lo que se enseña (por un botón, el sondeo o «Reintentar»), si el foco estaba en el
    // bloque (el botón pulsado puede haber desaparecido) va al botón del código o, si no lo hay, al
    // título. Si se está en otro sitio de la página, no se mueve
    afterRenderEffect(() => {
      const actual = this.vista();
      untracked(() => {
        const anterior = this.vistaPintada;
        this.vistaPintada = actual;
        if (anterior === undefined || anterior === actual) {
          return;
        }
        this.copiado.set(null);
        const activo = this.documento.activeElement;
        const sinFoco = activo === null || activo === this.documento.body;
        if ((sinFoco && this.focoDentro) || this.elemento.nativeElement.contains(activo)) {
          (this.botonCodigo() ?? this.titulo()).nativeElement.focus();
        }
      });
    });
  }

  protected alEntrarFoco(): void {
    this.focoDentro = true;
  }

  protected alSalirFoco(evento: FocusEvent): void {
    const destino = evento.relatedTarget as Node | null;
    if (destino !== null) {
      this.focoDentro = this.elemento.nativeElement.contains(destino);
      return;
    }
    // Sin destino es un clic en otra parte o el botón que se va del DOM: solo en el primer caso sigue conectado
    const origen = evento.target as Node;
    queueMicrotask(() => {
      if (origen.isConnected) {
        this.focoDentro = false;
      }
    });
  }

  protected reintentarCarga(): void {
    this.correo.cargar();
  }

  protected conectar(): void {
    this.lanzar(this.correo.conectar());
  }

  protected pedirOtroCodigo(): void {
    this.lanzar(this.correo.pedirOtroCodigo());
  }

  protected cancelar(): void {
    this.lanzar(this.correo.cancelar());
  }

  protected desconectar(estado: EstadoCorreo): void {
    const cuenta = estado.cuenta ?? 'tu cuenta';
    confirmar(this.dialog, {
      titulo: '¿Desconectar el correo?',
      mensaje: `RadarEmpleo dejará de poder enviar correos desde ${cuenta}. Para volver a usarlo habrá que conectarlo otra vez con un código. Si además quieres quitarle el permiso en Microsoft, hazlo en account.live.com/consent/Manage.`,
      confirmar: 'Desconectar',
    })
      .pipe(
        filter(Boolean),
        switchMap(() => {
          this.errorOperacion.set(null);
          return this.correo.desconectar();
        }),
      )
      .subscribe({ error: (error: ErrorApi) => this.alFallar(error) });
  }

  /**
   * En el mismo clic: el navegador solo deja abrir otra pestaña como respuesta directa a la pulsación.
   * El portapapeles se pide antes, mientras esta pestaña aún tiene el foco
   */
  protected copiarYAbrir(codigo: string, url: string): void {
    this.copiar(codigo, 'Código copiado. Pégalo en la pestaña de Microsoft que se acaba de abrir.');
    this.documento.defaultView?.open(url, '_blank', 'noopener');
  }

  protected copiarSolo(codigo: string, direccion: string): void {
    this.copiar(codigo, `Código copiado. Pégalo en ${direccion}.`);
  }

  private copiar(codigo: string, hecho: string): void {
    const fallo = (): void =>
      this.copiado.set(
        `No se ha podido copiar. Escribe el código a mano en ${DIRECCION_MICROSOFT}.`,
      );
    const portapapeles = navigator.clipboard as Clipboard | undefined;
    if (!portapapeles) {
      fallo();
      return;
    }
    portapapeles.writeText(codigo).then(() => this.copiado.set(hecho), fallo);
  }

  private lanzar(operacion: Observable<EstadoCorreo>): void {
    if (this.operando() !== null) {
      return;
    }
    this.errorOperacion.set(null);
    // Sin cortarla al salir de Ajustes: la respuesta deja el estado al día en el servicio
    operacion.subscribe({ error: (error: ErrorApi) => this.alFallar(error) });
  }

  private alFallar(error: ErrorApi): void {
    if (!this.destroyRef.destroyed) {
      this.errorOperacion.set(error.mensaje);
    }
  }
}
