import { TextFieldModule } from '@angular/cdk/text-field';
import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { confirmar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { AvisosService } from '../../../shared/services/avisos.service';
import { conMillares } from '../../../shared/utils/millares';
import {
  aplicarErroresServidor,
  mensajeError,
  obligatorio,
} from '../../../shared/utils/validadores';
import {
  BorradorRespuestas,
  CODIGOS_PERFIL,
  RespuestaHabitual,
} from '../../interfaces/perfil.interface';
import { PerfilService } from '../../services/perfil.service';

// Los mismos topes que la API (RespuestasHabituales.cs)
export const MAXIMO_RESPUESTAS = 40;
export const MAXIMO_PREGUNTA = 200;
export const MAXIMO_RESPUESTA = 1000;
export const MAXIMO_TOTAL = 20000;

const DEMASIADO_TEXTO =
  'Las respuestas habituales ocupan demasiado: como mucho 20.000 caracteres entre todas. Acorta alguna.';

/** Tras un «el perfil ha cambiado»: la lista escrita vale tal cual con el hash nuevo */
const PERFIL_CAMBIADO =
  'Mientras editabas, el perfil ha cambiado fuera de la app. Ya tienes la versión nueva y tu lista sigue aquí: pulsa «Guardar» otra vez.';

function iguales(a: RespuestaHabitual[], b: RespuestaHabitual[]): boolean {
  return (
    a.length === b.length &&
    a.every((r, i) => r.pregunta === b[i].pregunta && r.respuesta === b[i].respuesta)
  );
}

function contar(n: number, singular: string, plural: string): string | null {
  return n === 0 ? null : `${n} ${n === 1 ? singular : plural}`;
}

/** Lo que ha cambiado fuera, por pregunta: «1 nueva, 1 quitada y 2 cambiadas» (vacío si solo se han movido) */
function resumirCambios(antes: RespuestaHabitual[], ahora: RespuestaHabitual[]): string {
  const clave = (r: RespuestaHabitual) => r.pregunta.toLowerCase();
  const previas = new Map(antes.map((r) => [clave(r), r.respuesta]));
  const actuales = new Set(ahora.map(clave));
  const partes = [
    contar(ahora.filter((r) => !previas.has(clave(r))).length, 'nueva', 'nuevas'),
    contar(antes.filter((r) => !actuales.has(clave(r))).length, 'quitada', 'quitadas'),
    contar(
      ahora.filter((r) => previas.has(clave(r)) && previas.get(clave(r)) !== r.respuesta).length,
      'cambiada',
      'cambiadas',
    ),
  ].filter((parte) => parte !== null);
  return partes.length > 1
    ? `${partes.slice(0, -1).join(', ')} y ${partes[partes.length - 1]}`
    : (partes[0] ?? '');
}

/** Como la API: sin espacios en los extremos ni «:» al final (lo pone el formato del archivo) */
function limpiarPregunta(pregunta: string): string {
  return pregunta.trim().replace(/:+$/, '').trimEnd();
}

function unaLinea(control: AbstractControl): ValidationErrors | null {
  return /[\r\n]/.test(control.value as string)
    ? { lineas: 'Tiene que ir en una sola línea.' }
    : null;
}

/** Sin los espacios de los extremos, que la API quita */
function validarRespuesta(control: AbstractControl): ValidationErrors | null {
  return (control.value as string).trim().length > MAXIMO_RESPUESTA
    ? { larga: `La respuesta no puede pasar de ${conMillares(MAXIMO_RESPUESTA)} caracteres.` }
    : null;
}

/**
 * La sección «Respuestas habituales de formularios» del perfil como lista de pregunta y respuesta.
 * Desde el PC se añaden, cambian y borran aquí y «Guardar» manda la lista entera con el hash del
 * perfil leído; en el móvil, o si no se puede editar, solo se ve la lista. Si la sección tiene otras
 * líneas, solo enseña por qué se edita como texto.
 */
@Component({
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    NgTemplateOutlet,
    TextFieldModule,
  ],
  selector: 'app-respuestas-habituales',
  templateUrl: './respuestas-habituales.html',
  host: { class: 'block' },
})
export class RespuestasHabituales {
  private readonly perfilService = inject(PerfilService);
  private readonly avisos = inject(AvisosService);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Si desde aquí se puede guardar el perfil (lo decide la página) */
  readonly editable = input(false);
  /** Se han guardado, con el título de su sección (al guardar la primera, la API la crea al final) */
  readonly guardadas = output<string>();

  private readonly leidas = computed(() => this.perfilService.perfil()?.respuestasHabituales);
  /** Sin poder editar (el móvil, la demo) no se pide que la edite como texto */
  protected readonly motivoSoloTexto = computed(() => {
    const motivo = this.leidas()?.motivoSoloTexto ?? null;
    return motivo && !this.editable() ? motivo.replace(/\s*Edítala como texto\.\s*$/, '') : motivo;
  });
  private readonly originales = computed(() => this.leidas()?.respuestas ?? []);

  /** La respuesta abierta en el formulario (su posición; la de después de la última si es nueva) */
  protected readonly abierta = signal<number | null>(null);

  /**
   * Sin cambios la lista sigue al perfil leído; con cambios (o una respuesta abierta) manda el
   * borrador del servicio, que sobrevive a un 409 y a que la sección cambie de sitio
   */
  private readonly borrador = this.perfilService.borradorRespuestas;
  protected readonly lista = computed(() => this.borrador()?.lista ?? this.originales());

  protected readonly hayCambios = computed(() => !iguales(this.lista(), this.originales()));
  /** Mientras se editaba, la sección ha cambiado fuera: guardar pisa lo que hay ahora */
  private readonly cambiadaFuera = computed(
    () => this.hayCambios() && !iguales(this.borrador()?.base ?? [], this.originales()),
  );
  /** Qué se pisaría al guardar, entre paréntesis para los avisos; null si la sección no ha cambiado fuera */
  private readonly detalleFuera = computed(() => {
    if (!this.cambiadaFuera()) {
      return null;
    }
    const resumen = resumirCambios(this.borrador()?.base ?? [], this.originales());
    return resumen ? ` (${resumen})` : '';
  });
  /** Tras un 409 lo cuenta el error de encima: dos avisos a la vez diciendo lo mismo confunden */
  protected readonly avisoFuera = computed(() => {
    const detalle = this.detalleFuera();
    return detalle === null || this.errorGuardar() === PERFIL_CAMBIADO
      ? null
      : `Estas respuestas han cambiado fuera de la app mientras las editabas${detalle}. Si guardas, tu lista sustituye a la que hay ahora.`;
  });
  protected readonly llena = computed(() => this.lista().length >= MAXIMO_RESPUESTAS);
  /** Lo mismo que mide la API: la sección tal como queda escrita en el archivo */
  protected readonly total = computed(
    () =>
      this.lista()
        .map((r) => `- **${r.pregunta}**: ${r.respuesta}`)
        .join('\n').length,
  );
  protected readonly textoTotal = computed(
    () => `${conMillares(this.total())} de ${conMillares(MAXIMO_TOTAL)} caracteres en total`,
  );
  protected readonly pasaDelTotal = computed(() => this.total() > MAXIMO_TOTAL);

  protected readonly guardando = signal(false);
  /** Mientras vuelve a leer el perfil el hash aún es el viejo: guardar daría otro 409 */
  private readonly actualizando = this.perfilService.cargando;
  protected readonly textoGuardar = computed(() =>
    this.guardando() ? 'Guardando…' : this.actualizando() ? 'Actualizando…' : 'Guardar',
  );
  protected readonly errorGuardar = signal<string | null>(null);
  protected readonly textoError = computed(() => {
    const error = this.errorGuardar();
    const detalle = this.detalleFuera();
    return error === PERFIL_CAMBIADO && detalle !== null
      ? `Mientras editabas, estas respuestas han cambiado fuera de la app${detalle}. Tu lista sigue aquí: si pulsas «Guardar» otra vez, sustituye a la que hay ahora.`
      : error;
  });
  private confirmando = false;

  protected readonly formulario = new FormGroup({
    pregunta: new FormControl('', {
      nonNullable: true,
      validators: [unaLinea, (control) => this.validarPregunta(control.value as string)],
    }),
    respuesta: new FormControl('', {
      nonNullable: true,
      validators: [obligatorio, unaLinea, validarRespuesta],
    }),
  });
  protected readonly mensajeError = mensajeError;
  protected readonly campoPregunta = { nombre: 'La pregunta' };
  protected readonly campoRespuesta = {
    nombre: 'La respuesta',
    obligatorio: 'La respuesta está vacía.',
  };
  /** Los contadores miden lo mismo que la validación: sin lo que la API quita */
  protected largoPregunta(): number {
    return limpiarPregunta(this.formulario.controls.pregunta.value).length;
  }
  protected largoRespuesta(): number {
    return this.formulario.controls.respuesta.value.trim().length;
  }
  protected readonly maximoRespuestas = MAXIMO_RESPUESTAS;
  protected readonly maximoPregunta = MAXIMO_PREGUNTA;
  protected readonly maximoRespuesta = conMillares(MAXIMO_RESPUESTA);

  constructor() {
    // Sin cambios no hay nada que recuperar: el borrador dejaría la lista quieta en la próxima visita
    this.destroyRef.onDestroy(() => {
      if (!this.guardando() && !this.hayCambios()) {
        this.perfilService.descartarBorradorRespuestas();
      }
    });
  }

  /** Hay algo que se perdería al salir; mientras guarda también, por si el guardado falla */
  hayCambiosSinGuardar(): boolean {
    return (
      this.guardando() || this.hayCambios() || (this.abierta() !== null && this.formulario.dirty)
    );
  }

  /** Para seguir donde se estaba (al quedarse en la página tras «¿Salir sin guardar?») */
  enfocar(): void {
    const selector = this.abierta() !== null ? '#pregunta-habitual' : '#guardar-respuestas';
    this.elemento.nativeElement.querySelector<HTMLElement>(selector)?.focus();
  }

  protected anadir(): void {
    if (this.ocupado() || this.llena()) {
      return;
    }
    this.abrir(this.lista().length, { pregunta: '', respuesta: '' });
  }

  protected editar(indice: number): void {
    if (!this.ocupado()) {
      this.abrir(indice, this.lista()[indice]);
    }
  }

  protected borrar(indice: number): void {
    if (this.ocupado()) {
      return;
    }
    this.ponerLista(this.lista().filter((_, i) => i !== indice));
    // El foco a la que ocupa su sitio, a la anterior o, si no queda ninguna, a «Añadir»
    const siguiente = Math.min(indice, this.lista().length - 1);
    this.enfocarEn(siguiente >= 0 ? `#editar-respuesta-${siguiente}` : '#anadir-respuesta');
  }

  /** «Aceptar» de la respuesta abierta: cambia la lista, que aún falta guardar */
  protected aceptar(): void {
    const indice = this.abierta();
    if (indice === null) {
      return;
    }
    this.formulario.updateValueAndValidity();
    if (this.formulario.invalid) {
      this.formulario.markAllAsTouched();
      this.enfocarEn(
        this.formulario.controls.pregunta.invalid ? '#pregunta-habitual' : '#respuesta-habitual',
      );
      return;
    }
    const respuesta: RespuestaHabitual = {
      pregunta: limpiarPregunta(this.formulario.controls.pregunta.value),
      respuesta: this.formulario.controls.respuesta.value.trim(),
    };
    const lista = [...this.lista()];
    lista[indice] = respuesta;
    this.abierta.set(null);
    this.ponerLista(lista);
    this.enfocarEn(`#editar-respuesta-${indice}`);
  }

  protected cerrarRespuesta(): void {
    const indice = this.abierta();
    if (indice === null) {
      return;
    }
    this.abierta.set(null);
    // Sin cambios, la lista vuelve a seguir al perfil (pudo releerse con la respuesta abierta)
    const borrador = this.borrador();
    if (borrador && iguales(borrador.lista, borrador.base)) {
      this.perfilService.descartarBorradorRespuestas();
    }
    this.enfocarEn(
      indice < this.lista().length ? `#editar-respuesta-${indice}` : '#anadir-respuesta',
    );
  }

  /** En la pregunta, Intro pasa a la respuesta: enviar ya diría que la respuesta está vacía */
  protected alPulsarIntroPregunta(evento: Event): void {
    evento.preventDefault();
    this.elemento.nativeElement.querySelector<HTMLElement>('#respuesta-habitual')?.focus();
  }

  /** En la respuesta, Intro acepta (tiene que ir en una línea) */
  protected alPulsarIntro(evento: Event): void {
    evento.preventDefault();
    this.aceptar();
  }

  protected alPulsarEscape(evento: Event): void {
    evento.preventDefault();
    evento.stopPropagation();
    this.cerrarRespuesta();
  }

  protected descartar(): void {
    if (this.guardando() || this.confirmando) {
      return;
    }
    this.confirmando = true;
    confirmar(this.dialog, {
      titulo: '¿Descartar los cambios?',
      mensaje: 'Lo que has cambiado en tus respuestas habituales se perderá.',
      confirmar: 'Descartar cambios',
      cancelar: 'Seguir editando',
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((descarta) => {
        this.confirmando = false;
        if (descarta) {
          this.abierta.set(null);
          this.errorGuardar.set(null);
          this.perfilService.descartarBorradorRespuestas();
          this.enfocarEn('#anadir-respuesta');
        }
      });
  }

  protected guardar(): void {
    const perfil = this.perfilService.perfil();
    if (!perfil || this.ocupado() || this.abierta() !== null || !this.hayCambios()) {
      return;
    }
    if (this.pasaDelTotal()) {
      this.mostrarError(DEMASIADO_TEXTO);
      return;
    }
    const lista = this.lista();
    this.guardando.set(true);
    this.errorGuardar.set(null);
    // Sin cancelar al destruirse: un guardado empezado se termina aunque se salga de la página
    this.perfilService.guardarRespuestasHabituales(perfil.hash, lista).subscribe({
      next: (guardado) => {
        this.guardando.set(false);
        this.perfilService.descartarBorradorRespuestas();
        // Con aviso, ya lo enseña la página: «guardadas» a secas lo contradiría
        if (!guardado.aviso) {
          this.avisos.exito('Respuestas habituales guardadas.');
        }
        const indice = guardado.respuestasHabituales.indice;
        const titulo = indice === null ? undefined : guardado.secciones[indice]?.titulo;
        if (titulo !== undefined && !this.destroyRef.destroyed) {
          this.guardadas.emit(titulo);
        }
      },
      error: (error: ErrorApi) => {
        this.guardando.set(false);
        // Sí se ha guardado: el servicio vuelve a leer el perfil y la página enseña el aviso
        if (error.codigo === CODIGOS_PERFIL.guardadoSinComprobar) {
          this.perfilService.descartarBorradorRespuestas();
          return;
        }
        if (this.destroyRef.destroyed) {
          // Al volver a la página, la lista sigue en el borrador del servicio
          this.avisos.error(
            'No se han guardado tus respuestas habituales. Al volver al perfil las recuperarás.',
          );
          return;
        }
        this.alFallar(error, lista);
      },
    });
  }

  protected ocupado(): boolean {
    return this.guardando() || this.actualizando() || this.abierta() !== null;
  }

  /**
   * Un 400 de una respuesta abre esa respuesta con el mensaje junto a su campo; los demás errores
   * (el de toda la lista, los 409) van encima de la lista
   */
  private alFallar(error: ErrorApi, lista: RespuestaHabitual[]): void {
    const sueltos: string[] = [];
    for (const [clave, mensajes] of Object.entries(error.errores)) {
      const campo = /^respuestas\[(\d+)\]\.(pregunta|respuesta)$/i.exec(clave);
      const indice = campo ? Number(campo[1]) : -1;
      if (campo && indice < lista.length && this.abierta() === null) {
        const nombre = campo[2].toLowerCase();
        this.abrir(indice, lista[indice], false);
        // Después de pintar el formulario: al conectarse a su campo, el control se vuelve a validar
        afterNextRender(
          () => {
            aplicarErroresServidor(this.formulario, { [nombre]: mensajes });
            this.elemento.nativeElement.querySelector<HTMLElement>(`#${nombre}-habitual`)?.focus();
          },
          { injector: this.injector },
        );
      } else {
        sueltos.push(...mensajes);
      }
    }
    if (this.abierta() !== null && sueltos.length === 0) {
      return;
    }
    const mensaje = sueltos.length > 0 ? sueltos.join(' ') : error.mensaje;
    this.mostrarError(error.codigo === CODIGOS_PERFIL.cambiado ? PERFIL_CAMBIADO : mensaje);
  }

  private mostrarError(mensaje: string): void {
    this.errorGuardar.set(mensaje);
    this.enfocarEn('[data-error-respuestas]');
  }

  private abrir(indice: number, respuesta: RespuestaHabitual, enfocar = true): void {
    // Con una respuesta abierta la lista no se mueve aunque se vuelva a leer el perfil
    this.ponerLista(this.lista());
    this.formulario.reset(respuesta);
    this.abierta.set(indice);
    if (enfocar) {
      this.enfocarEn('#pregunta-habitual');
    }
  }

  private ponerLista(lista: RespuestaHabitual[]): void {
    this.errorGuardar.set(null);
    const borrador: BorradorRespuestas = {
      base: this.borrador()?.base ?? this.originales(),
      lista,
    };
    this.perfilService.guardarBorradorRespuestas(borrador);
  }

  /** Mira la pregunta ya limpia, como la guarda la API */
  private validarPregunta(valor: string): ValidationErrors | null {
    const pregunta = limpiarPregunta(valor);
    if (pregunta === '') {
      return { vacia: 'La pregunta está vacía.' };
    }
    if (pregunta.length > MAXIMO_PREGUNTA) {
      return { larga: `La pregunta no puede pasar de ${MAXIMO_PREGUNTA} caracteres.` };
    }
    if (pregunta.includes('*')) {
      return { asteriscos: 'La pregunta no puede llevar asteriscos.' };
    }
    if (pregunta.endsWith('\\')) {
      return { barra: 'La pregunta no puede acabar en «\\».' };
    }
    const abierta = untracked(this.abierta);
    const repetida = untracked(this.lista).some(
      (r, i) => i !== abierta && r.pregunta.toLowerCase() === pregunta.toLowerCase(),
    );
    return repetida ? { repetida: 'Ya tienes otra respuesta con esta pregunta.' } : null;
  }

  private enfocarEn(selector: string): void {
    afterNextRender(
      () => this.elemento.nativeElement.querySelector<HTMLElement>(selector)?.focus(),
      { injector: this.injector },
    );
  }
}
