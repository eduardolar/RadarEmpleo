import {
  afterRenderEffect,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Subscription } from 'rxjs';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { cuentaAtras } from '../../../correo/utils/textos-correo';
import { horaMadrid } from '../../../shared/utils/fechas-madrid';
import { mensajeError, obligatorio } from '../../../shared/utils/validadores';
import { DispositivosMovilService } from '../../services/dispositivos-movil.service';
import { DibujoQr, dibujarQr } from '../../utils/qr';

export interface DatosVincular {
  /** «Volver a vincular»: el nombre del móvil que se acaba de desvincular; el QR sale al abrir */
  nombre?: string;
}

/** Lo mismo que admite la API (DispositivoMovil.LargoNombre) */
export const MAXIMO_NOMBRE_MOVIL = 60;
export const INTERVALO_COMPROBAR_MS = 3000;
const INTERVALO_RELOJ_MS = 1000;
const UN_MINUTO_MS = 60_000;

interface QrPendiente {
  dibujo: DibujoQr;
  caduca: number;
  /** Los móviles que ya estaban: el que aparezca nuevo en la lista es el que ha escaneado el QR */
  conocidos: Set<number>;
}

/**
 * «Vincular un móvil»: pide el nombre, enseña el QR con su caducidad y, mientras está a la vista,
 * mira cada 3 s la lista para decir en cuanto el móvil se haya vinculado
 */
@Component({
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
  ],
  selector: 'app-dialogo-vincular',
  templateUrl: './dialogo-vincular.html',
})
export class DialogoVincular {
  private readonly servicio = inject(DispositivosMovilService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly datos = inject<DatosVincular | null>(MAT_DIALOG_DATA, { optional: true });

  /** «Volver a vincular»: el móvil ya está desvinculado, así que cerrar no cancela nada */
  protected readonly volviendo = Boolean(this.datos?.nombre);
  protected readonly titulo = this.volviendo ? 'Volver a vincular' : 'Vincular un móvil';
  protected readonly campoNombre = {
    nombre: 'El nombre',
    obligatorio: 'Ponle un nombre al móvil.',
  };
  protected readonly mensajeError = mensajeError;
  protected readonly maximo = MAXIMO_NOMBRE_MOVIL;

  protected readonly nombre = new FormControl(
    this.datos?.nombre ?? nombrePropuesto(this.servicio),
    {
      nonNullable: true,
      validators: [obligatorio, Validators.maxLength(MAXIMO_NOMBRE_MOVIL)],
    },
  );
  protected readonly formulario = new FormGroup({ nombre: this.nombre });

  protected readonly creando = signal(false);
  protected readonly error = signal<string | null>(null);
  private readonly qr = signal<QrPendiente | null>(null);
  private readonly ahora = signal(Date.now());

  protected readonly dibujo = computed(() => this.qr()?.dibujo ?? null);
  protected readonly caducado = computed(() => {
    const qr = this.qr();
    return qr !== null && this.ahora() >= qr.caduca;
  });
  private readonly ultimoMinuto = computed(() => {
    const qr = this.qr();
    return qr !== null && qr.caduca - this.ahora() <= UN_MINUTO_MS;
  });
  protected readonly caducidad = computed(() => {
    const qr = this.qr();
    return qr
      ? { hora: horaMadrid(new Date(qr.caduca)), quedan: cuentaAtras(qr.caduca - this.ahora()) }
      : null;
  });

  protected readonly nuevo = computed(() => {
    const qr = this.qr();
    return qr ? (this.servicio.dispositivos()?.find((d) => !qr.conocidos.has(d.id)) ?? null) : null;
  });

  protected readonly vista = computed(() => {
    if (this.nuevo()) {
      return 'vinculado';
    }
    if (this.qr() === null) {
      return 'nombre';
    }
    return this.caducado() ? 'caducado' : 'qr';
  });

  /** Solo cambia en los momentos que importan: la cuenta atrás no se lee cada segundo */
  protected readonly anuncio = computed(() => {
    if (this.creando()) {
      return 'Creando el QR…';
    }
    switch (this.vista()) {
      case 'vinculado':
        return `«${this.nuevo()!.nombre}» ya está vinculado.`;
      case 'caducado':
        return 'El QR ha caducado.';
      case 'qr':
        return this.ultimoMinuto()
          ? 'Queda menos de un minuto para que caduque el QR.'
          : `QR listo. Caduca a las ${this.caducidad()!.hora}.`;
      default:
        return '';
    }
  });

  private readonly foco = viewChild('foco', { read: ElementRef<HTMLElement> });
  private vistaPintada: string | undefined;
  private peticion?: Subscription;

  constructor() {
    this.destroyRef.onDestroy(() => this.peticion?.unsubscribe());

    // Reloj y comprobación de la lista solo mientras el QR vale y nadie lo ha usado
    effect((alLimpiar) => {
      if (this.qr() === null || this.caducado() || this.nuevo() !== null) {
        return;
      }
      const reloj = setInterval(() => this.ahora.set(Date.now()), INTERVALO_RELOJ_MS);
      let comprobando: Subscription | undefined;
      const comprobar = setInterval(() => {
        if (comprobando === undefined || comprobando.closed) {
          // Un fallo suelto (la red) no corta nada: se vuelve a mirar a los 3 s
          comprobando = this.servicio.actualizarLista().subscribe({ error: () => undefined });
        }
      }, INTERVALO_COMPROBAR_MS);
      alLimpiar(() => {
        clearInterval(reloj);
        clearInterval(comprobar);
        comprobando?.unsubscribe();
      });
    });

    // El botón pulsado desaparece al cambiar de paso: el foco va a lo nuevo (el QR o su botón)
    afterRenderEffect(() => {
      const actual = this.vista();
      untracked(() => {
        const anterior = this.vistaPintada;
        this.vistaPintada = actual;
        if (anterior !== undefined && anterior !== actual) {
          this.foco()?.nativeElement.focus();
        }
      });
    });

    if (this.datos?.nombre) {
      this.crear();
    }
  }

  protected crear(): void {
    if (this.creando()) {
      return;
    }
    if (this.nombre.invalid) {
      this.nombre.markAsTouched();
      return;
    }
    this.creando.set(true);
    this.error.set(null);
    this.peticion = this.servicio.crearVinculo(this.nombre.value.trim()).subscribe({
      next: (vinculo) => {
        this.ahora.set(Date.now());
        this.qr.set({
          dibujo: dibujarQr(vinculo.url),
          caduca: Date.parse(vinculo.caduca),
          conocidos: new Set((this.servicio.dispositivos() ?? []).map((d) => d.id)),
        });
        this.creando.set(false);
      },
      error: (error: ErrorApi) => {
        const delNombre = error.errores['nombre'];
        if (delNombre?.length) {
          this.nombre.setErrors({ servidor: delNombre.join(' ') });
          this.nombre.markAsTouched();
        } else if (this.datos?.nombre && this.qr() === null) {
          // El móvil ya se ha desvinculado antes de abrir el diálogo: que no parezca que sigue igual
          this.error.set(
            `«${this.datos.nombre}» ya está desvinculado. Prueba otra vez a crear el QR. ${error.mensaje}`,
          );
        } else {
          this.error.set(error.mensaje);
        }
        this.creando.set(false);
      },
    });
  }
}

/** «Mi móvil» para el primero; si ya hay alguno, «Móvil 2», «Móvil 3»… */
function nombrePropuesto(servicio: DispositivosMovilService): string {
  const vinculados = servicio.dispositivos()?.length ?? 0;
  return vinculados === 0 ? 'Mi móvil' : `Móvil ${vinculados + 1}`;
}
