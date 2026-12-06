import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  linkedSignal,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogModule,
  MatDialogRef,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router } from '@angular/router';
import { filter, Observable, startWith, switchMap } from 'rxjs';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { CorreoService } from '../../../correo/services/correo.service';
import { urlArchivo } from '../../../documentos/utils/url-archivo';
import {
  confirmar,
  confirmarSalirSinGuardar,
  intentosDeCerrar,
} from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { AvisosService } from '../../../shared/services/avisos.service';
import {
  aplicarErroresServidor,
  CampoFormulario,
  mensajeError,
  obligatorio,
} from '../../../shared/utils/validadores';
import {
  AdjuntoEnvio,
  CODIGOS_ENVIO,
  CorreoEnvio,
  Envio,
  EstadoEnvio,
} from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import {
  ETIQUETA_ESTADO_ENVIO,
  MENSAJE_CODIGO_ENVIO,
  tamanoAdjunto,
  TEXTO_SOLO_PC,
  textoErrorEnvio,
} from '../../utils/textos-envio';

export interface DatosDialogoEnviarCorreo {
  candidaturaId: number;
  /** El que ya tiene la candidatura (un borrador): se abre con su id, sin intentar crear otro */
  envioId?: number;
  empresa: string;
  puesto: string;
}

export const TEXTO_YA_CREANDO = 'Ya se está abriendo el correo; espera un momento.';
export const TEXTO_SIN_CONFIRMAR =
  'No sabemos si ha salido. Míralo en la carpeta Enviados de Outlook y después, en la ficha, pulsa «Sí, salió» o «No salió». No lo vuelvas a enviar hasta comprobarlo.';
export const TEXTO_LISTO = 'Borrador listo. Revisa a quién va y pulsa «Enviar correo».';
export const TEXTO_ENVIANDO = 'Enviando el correo…';
/** Solo en el diálogo: aquí se sabe que lo que se acaba de cambiar no se ha guardado */
export const TEXTO_RESUMEN_CAMBIADO =
  'Este correo se ha cambiado desde otra ventana. Ahora ves cómo quedó guardado; lo que cambiaste aquí no se ha guardado. Revísalo y vuelve a pulsar «Enviar correo».';
export const TEXTO_RESUMEN_CAMBIADO_SIN_CAMBIOS =
  'Este correo se ha cambiado desde otra ventana. Ahora ves cómo quedó guardado: revísalo y vuelve a pulsar «Enviar correo».';
export const TEXTO_ESPERA = 'Espera a que termine.';
export const TEXTO_DESCARTADO = 'Borrador descartado.';
export const TEXTO_NO_EXISTE = 'Este correo ya no existe. Pulsa «Reintentar» para escribir otro.';
export const TEXTO_CANDIDATURA_NO_EXISTE = 'Esta candidatura ya no existe.';
export function textoCuentaGuardada(cuenta: string | null): string {
  return `Listo: ahora sale desde ${cuenta ?? 'la cuenta conectada'}. Revísalo y pulsa «Enviar correo».`;
}

/** El título dice en qué ha quedado */
const TITULO_ESTADO: Partial<Record<EstadoEnvio, string>> = {
  Enviada: 'Correo enviado',
  SinConfirmar: 'Correo sin confirmar',
  Cancelada: 'Borrador descartado',
  Fallido: 'El correo no salió',
};

const CAMPOS: Record<'para' | 'asunto' | 'cuerpo', CampoFormulario> = {
  para: { nombre: 'La dirección', obligatorio: 'Escribe a quién va el correo.' },
  asunto: { nombre: 'El asunto', obligatorio: 'Escribe el asunto.' },
  cuerpo: { nombre: 'El texto', obligatorio: 'Escribe el texto del correo.' },
};

function normalizarCuenta(cuenta: string | null): string {
  return (cuenta ?? '').trim().toLowerCase();
}

function esCarta(adjunto: AdjuntoEnvio): boolean {
  return adjunto.tipo === 'Carta';
}

function nuevoFormulario(envio: Envio | null) {
  return new FormGroup({
    para: new FormControl(envio?.para ?? '', { nonNullable: true, validators: [obligatorio] }),
    asunto: new FormControl(envio?.asunto ?? '', { nonNullable: true, validators: [obligatorio] }),
    cuerpo: new FormControl(envio?.cuerpo ?? '', { nonNullable: true, validators: [obligatorio] }),
  });
}

/**
 * «Enviar por correo» desde la ficha: crea el borrador (o abre el que ya ocupa la candidatura), lo
 * enseña para revisarlo y lo envía. El envío que se ve es siempre el de la señal del servicio: si
 * cambia en la API (otro hash), los campos se rehacen con lo guardado. Se cierra solo al enviarse,
 * devolviendo el envío; si no se sabe si salió o falla, se queda con el mensaje
 */
@Component({
  imports: [
    NgTemplateOutlet,
    ReactiveFormsModule,
    MatDialogModule,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressBarModule,
    FechaMadridPipe,
  ],
  selector: 'app-dialogo-enviar-correo',
  templateUrl: './dialogo-enviar-correo.html',
})
export class DialogoEnviarCorreo {
  private readonly envios = inject(EnviosService);
  private readonly correo = inject(CorreoService);
  private readonly avisos = inject(AvisosService);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly sistema = inject(SistemaService);
  /** Si en la ficha está «Ya lo he corregido» (lo que dice AdjuntoCambiado) */
  private readonly conBotonCorregir = computed(
    () => this.sistema.info()?.agentesDisponibles === true,
  );
  private readonly encabezado = viewChild.required<ElementRef<HTMLElement>>('encabezado');
  /** «Enviar correo» o «Guardar la vista previa», el que esté */
  private readonly principal = viewChild('principal', { read: ElementRef<HTMLElement> });
  private readonly dialogRef = inject<MatDialogRef<DialogoEnviarCorreo, Envio>>(MatDialogRef);

  protected readonly datos = inject<DatosDialogoEnviarCorreo>(MAT_DIALOG_DATA);
  protected readonly tamanoAdjunto = tamanoAdjunto;
  protected readonly urlArchivo = urlArchivo;
  /** Desde el móvil, de los adjuntos solo el nombre: la API no da el archivo (D7 de la F12) */
  protected readonly desdeElMovil = this.sistema.desdeElMovil;
  protected readonly textoSinConfirmar = TEXTO_SIN_CONFIRMAR;
  protected readonly textoSoloPc = TEXTO_SOLO_PC;
  protected readonly etiquetas = ETIQUETA_ESTADO_ENVIO;

  private readonly envioId = signal<number | null>(null);
  /** Se ha llegado por un 409 EnvioActivo: el servicio lo está trayendo */
  protected readonly yaHabia = signal(false);
  protected readonly errorCarga = signal<ErrorApi | null>(null);
  /** Crear ha dado 404: no hay nada que reintentar */
  private readonly candidaturaNoExiste = signal(false);
  /** Un error al enviar, guardar o descartar que no es de un campo */
  protected readonly errorEnvio = signal<string | null>(null);
  protected readonly anuncio = signal('');
  /** Solo se ve si no está ya en pantalla; si no, se lee sin verse (no sale dos veces) */
  protected readonly anuncioVisible = signal(false);

  protected readonly envio = computed(() => {
    const id = this.envioId();
    return id === null ? null : (this.envios.envios().get(id) ?? null);
  });
  /** Solo avisa cuando cambia lo guardado (otro hash), no con cada lectura igual */
  private readonly guardado = computed(() => this.envio(), {
    equal: (a, b) => a?.id === b?.id && a?.hashResumen === b?.hashResumen,
  });
  protected readonly formulario = computed(() => nuevoFormulario(this.guardado()));
  protected readonly conCarta = linkedSignal(
    () => this.guardado()?.adjuntos.some(esCarta) ?? false,
  );
  /** La cuenta conectada, para comparar; null si no hay ninguna */
  private readonly conectada = computed(() => {
    const estado = this.correo.estado();
    // «Conectado» sin cuenta (no debería pasar) cuenta como ninguna: si no, todo borrador pediría
    // volver a guardarse con una cuenta vacía
    return estado?.estado === 'Conectado' ? normalizarCuenta(estado.cuenta) || null : null;
  });
  /**
   * Hay que volver a guardar el borrador con la cuenta conectada: si se hizo con otra (o sin
   * ninguna), enviarlo daría siempre CuentaCambiada. También tras ese 409, hasta que cambie el hash
   * o el estado del correo
   */
  protected readonly cuentaCambiada = linkedSignal(() => {
    const guardado = this.guardado();
    const conectada = this.conectada();
    return (
      !!guardado && conectada !== null && normalizarCuenta(guardado.cuentaRemitente) !== conectada
    );
  });

  /**
   * El envío que se veía ya no está: el servicio lo ha olvidado tras un 404 (en una relectura suya,
   * que el diálogo no ve). Vuelve a false al cambiar de envío
   */
  private readonly desaparecido = linkedSignal<{ id: number | null; envio: Envio | null }, boolean>(
    {
      source: () => ({ id: this.envioId(), envio: this.envio() }),
      computation: ({ id, envio }, previo) =>
        envio === null &&
        previo !== undefined &&
        previo.source.id === id &&
        (previo.source.envio !== null || previo.value),
    },
  );

  protected readonly fase = computed(() => {
    // Primero el envío: si la lectura del diálogo falla pero llega la del servicio, se enseña
    const envio = this.envio();
    // Se lee siempre: el linkedSignal solo recuerda lo que había si se calcula también con el envío
    const desaparecido = this.desaparecido();
    if (!envio) {
      return this.errorCarga() || desaparecido || this.candidaturaNoExiste() ? 'error' : 'cargando';
    }
    return envio.estado === 'EsperaTuOk' && envio.puedeEditar ? 'borrador' : 'resultado';
  });
  /** Lo escrito en Para (el formulario se rehace con cada hash) */
  protected readonly paraEscrito = toSignal(
    toObservable(this.formulario).pipe(
      switchMap(({ controls }) => controls.para.valueChanges.pipe(startWith(controls.para.value))),
    ),
    { initialValue: '' },
  );
  /** Por qué no se ha podido abrir; null si es un error con su `codigo` (sin «Reintentar») */
  protected readonly textoErrorCarga = computed(() => {
    const error = this.errorCarga();
    if (this.candidaturaNoExiste()) {
      return TEXTO_CANDIDATURA_NO_EXISTE;
    }
    if (this.desaparecido() || error?.estado === 404) {
      return TEXTO_NO_EXISTE;
    }
    return error ? textoErrorEnvio(error, 'crear', this.conBotonCorregir()) : '';
  });
  /** Sin `codigo` (sin red, 404, ya creando…) se puede volver a probar */
  protected readonly puedeReintentar = computed(
    () =>
      !this.candidaturaNoExiste() &&
      (this.desaparecido() || this.errorCarga()?.codigo === undefined),
  );
  protected readonly titulo = computed(() => {
    const envio = this.envio();
    return (envio && TITULO_ESTADO[envio.estado]) ?? 'Enviar por correo';
  });
  /** Un solo aviso rojo: el error de lo último que se ha pedido o, si no, por qué no salió */
  protected readonly alerta = computed(
    () => this.errorEnvio() ?? (this.fase() === 'borrador' ? (this.envio()?.error ?? null) : null),
  );
  protected readonly operacion = computed(() => {
    const envio = this.envio();
    return envio ? this.envios.operacionEn(envio.id) : null;
  });
  protected readonly ocupado = computed(() => this.operacion() !== null);

  protected readonly carta = computed(
    () => this.envio()?.adjuntosDisponibles.find(esCarta) ?? null,
  );
  /** Los que irán: los del borrador sin la carta, y la carta si está marcada */
  protected readonly adjuntos = computed(() => {
    const envio = this.envio();
    const carta = this.carta();
    if (!envio) {
      return [];
    }
    const sinCarta = envio.adjuntos.filter((a) => !esCarta(a));
    return carta && this.conCarta() ? [...sinCarta, carta] : sinCarta;
  });

  /** La cuenta que sale en «De»: la de la vista previa o, si no tiene, la conectada */
  protected readonly cuenta = computed(
    // Con || y no ??: una cuenta vacía es que no hay ninguna
    () => this.envio()?.cuentaRemitente || this.correo.estado()?.cuenta || null,
  );
  /** A quién va, para el resumen junto a los botones; solo si se puede enviar */
  protected readonly resumenPara = computed(() =>
    !this.sinCorreo() && this.envio()?.puedeConfirmar ? this.paraEscrito().trim() : '',
  );
  protected readonly cuentaConectada = computed(() => this.correo.estado()?.cuenta ?? null);
  /** Por qué no se puede pulsar «Enviar correo», y el resumen de a quién va */
  protected readonly describeEnviar = computed(
    () =>
      [
        this.resumenPara() ? 'resumen-envio' : '',
        this.sinCorreo() ? 'sin-correo' : '',
        this.envio()?.puedeConfirmar === false && !this.sinCorreo() ? 'solo-pc' : '',
      ]
        .filter((id) => id !== '')
        .join(' ') || null,
  );
  protected readonly sinCorreo = computed(() => {
    const estado = this.correo.estado();
    return estado ? estado.estado !== 'Conectado' : this.envio()?.cuentaRemitente == null;
  });
  protected readonly puedeEnviar = computed(
    () =>
      this.fase() === 'borrador' &&
      !this.ocupado() &&
      !this.sinCorreo() &&
      !this.cuentaCambiada() &&
      this.envio()?.puedeConfirmar === true,
  );

  constructor() {
    // Se abre con disableClose: Esc y el clic fuera pasan por aquí
    intentosDeCerrar(this.dialogRef)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.cerrar());
    this.correo.cargar();
    if (this.datos.envioId === undefined) {
      this.crear();
    } else {
      this.yaHabia.set(true);
      this.envioId.set(this.datos.envioId);
      this.leer(this.datos.envioId);
    }

    // Al pasar de borrador a otra cosa (o al revés), o al cambiar «Enviar correo» por «Guardar la
    // vista previa», desaparece el botón que podía tener el foco
    effect(() => {
      this.fase();
      this.cuentaCambiada();
      untracked(() => this.recuperarFoco());
    });
  }

  protected errorCampo(campo: 'para' | 'asunto' | 'cuerpo'): string {
    return mensajeError(this.formulario().controls[campo].errors, CAMPOS[campo]);
  }

  /** «Reintentar» desaparece con el error: el foco, al título */
  protected reintentar(): void {
    const id = this.envioId();
    // Con un 404 ese envío ya no existe: se crea otro
    if (
      this.yaHabia() &&
      id !== null &&
      this.errorCarga()?.estado !== 404 &&
      !this.desaparecido()
    ) {
      this.leer(id);
    } else {
      this.crear();
    }
    this.recuperarFoco();
  }

  protected enviar(): void {
    const envio = this.envio();
    // disabledInteractive deja pulsar el botón desactivado: se corta aquí
    if (!envio || !this.puedeEnviar()) {
      return;
    }
    const formulario = this.formulario();
    if (formulario.invalid) {
      formulario.markAllAsTouched();
      this.elemento.nativeElement.querySelector<HTMLElement>('.ng-invalid[matInput]')?.focus();
      return;
    }
    this.errorEnvio.set(null);
    this.anunciar(TEXTO_ENVIANDO);
    const cambios = this.cambios(envio);
    // Sin cancelar al destruirse: el servicio sigue el envío aunque el diálogo ya no esté
    this.envios.enviar(envio, cambios).subscribe({
      next: (final) => {
        if (final.estado === 'Enviada') {
          // Salió, pero la API avisa de algo (no se pudo anotar en la ficha): eso es lo que importa
          if (final.error) {
            this.avisos.error(final.error);
          } else {
            this.avisos.exito(`Correo enviado a ${final.para}.`);
          }
          this.dialogRef.close(final);
        } else {
          // El aviso del resultado aparece junto con su contenedor: así se lee seguro
          this.anunciar(this.textoResultado(final));
        }
      },
      error: (error: ErrorApi) => this.alFallar(error, 'enviar', cambios !== null),
    });
  }

  /** Tras un CuentaCambiada: guarda lo que se ve con la cuenta conectada ahora, sin enviarlo */
  protected guardarVistaPrevia(): void {
    const envio = this.envio();
    // Sin comprobar los campos: si falta alguno, la API lo dice con un 400 por campo
    if (!envio || this.ocupado()) {
      return;
    }
    this.errorEnvio.set(null);
    const habiaCambios = this.cambios(envio) !== null;
    this.envios.editar(envio, this.correoActual()).subscribe({
      next: (guardado) => this.anunciar(textoCuentaGuardada(guardado.cuentaRemitente), true),
      error: (error: ErrorApi) => this.alFallar(error, 'editar', habiaCambios),
    });
  }

  protected descartar(): void {
    confirmar(this.dialog, {
      titulo: '¿Descartar el borrador?',
      mensaje: 'El correo no se enviará. Si quieres, podrás preparar otro desde la ficha.',
      confirmar: 'Descartar borrador',
      cancelar: 'Seguir con el correo',
    })
      .pipe(filter(Boolean), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        // El de ahora, no el de antes de preguntar: puede haber cambiado entretanto
        const envio = this.envio();
        if (!envio) {
          return;
        }
        if (envio.estado !== 'EsperaTuOk') {
          this.errorEnvio.set(MENSAJE_CODIGO_ENVIO[CODIGOS_ENVIO.noEditable]);
          // El cierre de la confirmación devuelve el foco a «Descartar», que ya no está
          this.recuperarFoco();
          return;
        }
        this.errorEnvio.set(null);
        this.envios.cancelar(envio).subscribe({
          next: () => {
            this.avisos.exito(TEXTO_DESCARTADO);
            this.dialogRef.close();
          },
          error: (error: ErrorApi) => this.alFallar(error, 'cancelar'),
        });
      });
  }

  protected cerrar(): void {
    this.salir(() => {
      const envio = this.envio();
      this.dialogRef.close(envio?.estado === 'Enviada' ? envio : undefined);
    });
  }

  /** «Conéctalo en Ajustes»: se navega solo si de verdad se cierra el diálogo */
  protected irAAjustes(evento: MouseEvent): void {
    // Con Ctrl o Cmd se abre en otra pestaña: el diálogo se queda como está
    if (evento.ctrlKey || evento.metaKey) {
      return;
    }
    evento.preventDefault();
    this.salir(() => {
      this.dialogRef.close();
      void this.router.navigateByUrl('/ajustes');
    });
  }

  /** Mientras espera a la API no se cierra; con cambios sin guardar, pregunta antes */
  private salir(accion: () => void): void {
    if (this.ocupado()) {
      this.anunciar(TEXTO_ESPERA, true);
      return;
    }
    const envio = this.envio();
    if (this.fase() !== 'borrador' || !envio || this.cambios(envio) === null) {
      accion();
      return;
    }
    confirmarSalirSinGuardar(this.dialog, {
      mensaje:
        'Lo que has cambiado en este correo se perderá. El borrador se queda como estaba y puedes abrirlo otra vez desde la ficha.',
      confirmar: 'Cerrar sin guardar',
      cancelar: 'Seguir con el correo',
    })
      .pipe(filter(Boolean), takeUntilDestroyed(this.destroyRef))
      .subscribe(accion);
  }

  private crear(): void {
    this.errorCarga.set(null);
    this.desaparecido.set(false);
    this.candidaturaNoExiste.set(false);
    this.yaHabia.set(false);
    let recibido = false;
    this.envios
      .crear(this.datos.candidaturaId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (envio) => {
          recibido = true;
          this.envioId.set(envio.id);
          this.anunciar(TEXTO_LISTO);
        },
        error: (error: ErrorApi) => {
          if (error.codigo === CODIGOS_ENVIO.activo && error.envioActivoId !== undefined) {
            this.yaHabia.set(true);
            this.envioId.set(error.envioActivoId);
            this.leer(error.envioActivoId);
          } else if (error.estado === 404) {
            this.candidaturaNoExiste.set(true);
          } else {
            this.errorCarga.set(error);
          }
        },
        complete: () => {
          if (!recibido) {
            this.errorCarga.set({ estado: 0, mensaje: TEXTO_YA_CREANDO, errores: {} });
          }
        },
      });
  }

  /**
   * El que ya ocupa la candidatura. El servicio también lo relee, pero si esa lectura falla el
   * diálogo se quedaría cargando: esta trae el error y deja reintentar
   */
  private leer(id: number): void {
    this.errorCarga.set(null);
    this.desaparecido.set(false);
    this.envios
      .obtener(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (envio) => {
          if (envio.estado === 'EsperaTuOk' && envio.puedeEditar) {
            this.anunciar(TEXTO_LISTO);
          }
        },
        error: (error: ErrorApi) => this.errorCarga.set(error),
      });
  }

  private alFallar(
    error: ErrorApi,
    operacion: 'enviar' | 'editar' | 'cancelar',
    habiaCambios = false,
  ): void {
    this.anunciar('');
    if (error.estado === 404) {
      // El servicio lo ha olvidado: sin esto el diálogo volvería a «Preparando el borrador…»
      this.errorCarga.set(error);
      return;
    }
    if (error.estado === 400) {
      // Los de un campo salen debajo de él; los demás, juntos al final
      const sueltos = aplicarErroresServidor(this.formulario(), error.errores);
      const sinCampo = Object.keys(error.errores).length === 0;
      this.errorEnvio.set(sinCampo ? error.mensaje : sueltos.join(' ') || null);
      afterNextRender(
        () =>
          this.elemento.nativeElement.querySelector<HTMLElement>('.ng-invalid[matInput]')?.focus(),
        { injector: this.injector },
      );
      return;
    }
    // Con un 409 o sin respuesta, el servicio vuelve a pedir el envío: lo que cambie se verá solo
    this.errorEnvio.set(
      error.codigo !== CODIGOS_ENVIO.resumenCambiado
        ? textoErrorEnvio(error, operacion, this.conBotonCorregir())
        : habiaCambios
          ? TEXTO_RESUMEN_CAMBIADO
          : TEXTO_RESUMEN_CAMBIADO_SIN_CAMBIOS,
    );
    if (error.codigo === CODIGOS_ENVIO.cuentaCambiada) {
      this.cuentaCambiada.set(true);
      // Para que «→ ahora:» enseñe la cuenta conectada de verdad
      this.correo.cargar();
    }
  }

  private anunciar(texto: string, visible = false): void {
    this.anuncio.set(texto);
    this.anuncioVisible.set(visible);
  }

  /** Lo que se lee al acabar sin enviarse: sin confirmar, o por qué no salió */
  private textoResultado(envio: Envio): string {
    if (envio.estado === 'SinConfirmar') {
      return TEXTO_SIN_CONFIRMAR;
    }
    if (envio.estado === 'Fallido') {
      return envio.error ?? ETIQUETA_ESTADO_ENVIO.Fallido;
    }
    return '';
  }

  private cambios(envio: Envio): CorreoEnvio | null {
    const actual = this.correoActual();
    const ids = (lista: AdjuntoEnvio[]) =>
      lista
        .map((a) => a.documentoId)
        .sort()
        .join();
    const iguales =
      actual.para === envio.para &&
      actual.asunto === envio.asunto &&
      actual.cuerpo === envio.cuerpo &&
      ids(this.adjuntos()) === ids(envio.adjuntos);
    return iguales ? null : actual;
  }

  private correoActual(): CorreoEnvio {
    const { para, asunto, cuerpo } = this.formulario().getRawValue();
    return {
      para: para.trim(),
      asunto: asunto.trim(),
      cuerpo,
      adjuntosIds: this.adjuntos().map((a) => a.documentoId),
    };
  }

  /**
   * Si el foco estaba en algo que ya no está y ha caído en la página: al botón principal si lo hay
   * (el que ha sustituido al que lo tenía) y, si no, al título
   */
  private recuperarFoco(): void {
    afterNextRender(
      () => {
        const documento = this.elemento.nativeElement.ownerDocument;
        if (!documento.activeElement || documento.activeElement === documento.body) {
          (this.principal() ?? this.encabezado()).nativeElement.focus();
        }
      },
      { injector: this.injector },
    );
  }
}

/** Abre «Enviar por correo». Emite el envío si salió, o undefined si se cierra sin enviarlo */
export function abrirDialogoEnviarCorreo(
  dialog: MatDialog,
  datos: DatosDialogoEnviarCorreo,
): Observable<Envio | undefined> {
  return dialog
    .open<DialogoEnviarCorreo, DatosDialogoEnviarCorreo, Envio>(DialogoEnviarCorreo, {
      data: datos,
      // Al título: mientras carga no hay otra cosa y en el móvil un campo con el foco sacaría el teclado
      autoFocus: 'first-heading',
      width: '40rem',
      maxWidth: '95vw',
      disableClose: true,
    })
    .afterClosed();
}
