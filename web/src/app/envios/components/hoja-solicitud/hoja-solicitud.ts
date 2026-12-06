import { Component, computed, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { filter, Observable } from 'rxjs';
import { enlaceHttps } from '../../../candidaturas/utils/normalizar-enlace';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { urlArchivo } from '../../../documentos/utils/url-archivo';
import {
  confirmar,
  DatosConfirmacion,
} from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { AvisosService } from '../../../shared/services/avisos.service';
import {
  anunciarOtraVez,
  copiarAlPortapapeles,
  TEXTO_NO_COPIADO,
} from '../../../shared/utils/portapapeles';
import { Envio, HojaEnvio } from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import { PreguntasFormulario } from '../preguntas-formulario/preguntas-formulario';
import {
  nombreCanal,
  tamanoAdjunto,
  TEXTO_SIN_RESPUESTAS,
  TEXTO_SOLICITUD_YA_NO_EXISTE,
  textoErrorPortal,
} from '../../utils/textos-envio';

/** Lo más que admite la API como texto de confirmación */
export const LARGO_CONFIRMACION = 200;

export function confirmarYaEnviada(portal: string): DatosConfirmacion {
  return {
    titulo: `¿Ya la has enviado en ${portal}?`,
    mensaje: 'Pasará a «Enviada» y te recordaremos el seguimiento en 7 días. No se puede deshacer.',
    confirmar: 'Sí, ya la he enviado',
    cancelar: 'Volver',
  };
}

export const CONFIRMAR_DESCARTAR: DatosConfirmacion = {
  titulo: '¿Descartar la solicitud?',
  mensaje: 'Tu CV y tu carta siguen listos: podrás solicitarla otra vez o enviarla por correo.',
  confirmar: 'Descartar solicitud',
  cancelar: 'Volver',
};

/**
 * La hoja de una solicitud por el portal (F10a): Eduardo solicita él mismo en su navegador con lo que
 * hay aquí (el enlace de la oferta, los PDF, la carta y sus respuestas habituales para copiar) y luego
 * dice «Ya la he enviado» o la descarta. La app nunca abre la oferta ni toca el portal: el enlace solo
 * se abre si se pulsa. Sin `acciones` (el móvil, la demo) se ve y se copia, pero no se cambia nada.
 *
 * La hoja se vuelve a pedir cuando cambia el resumen del envío (otra pestaña, un 409 ResumenCambiado)
 */
@Component({
  imports: [MatButtonModule, MatFormFieldModule, MatInputModule, PreguntasFormulario, RouterLink],
  selector: 'app-hoja-solicitud',
  templateUrl: './hoja-solicitud.html',
  host: { class: 'block' },
})
export class HojaSolicitud {
  private readonly envios = inject(EnviosService);
  private readonly dialog = inject(MatDialog);
  private readonly avisos = inject(AvisosService);
  private readonly destroyRef = inject(DestroyRef);
  /** Desde el móvil, los PDF solo por su nombre: la API no da el archivo (D7 de la F12) */
  protected readonly desdeElMovil = inject(SistemaService).desdeElMovil;

  /** Una solicitud por el portal en LoTerminasTu */
  readonly envio = input.required<Envio>();
  /** Se puede decir que se envió y descartarla (desde el PC y fuera de la demo) */
  readonly acciones = input(false);

  protected readonly urlArchivo = urlArchivo;
  protected readonly tamanoAdjunto = tamanoAdjunto;
  protected readonly textoSinRespuestas = TEXTO_SIN_RESPUESTAS;
  protected readonly largoConfirmacion = LARGO_CONFIRMACION;

  // Primitivos: releer el envío trae otro objeto igual, y eso no tiene que volver a pedir la hoja
  private readonly id = computed(() => this.envio().id);
  private readonly hashEnvio = computed(() => this.envio().hashResumen);
  protected readonly portal = computed(() => nombreCanal(this.envio().canal));
  protected readonly hoja = signal<HojaEnvio | null>(null);
  /** Como la API: solo un enlace https se abre desde aquí */
  protected readonly enlaceOferta = computed(() => enlaceHttps(this.hoja()?.enlace));
  protected readonly errorCarga = signal<string | null>(null);
  private readonly intento = signal(0);
  protected readonly texto = signal('');
  protected readonly copiado = signal('');
  /** Lo último copiado (la carta o el número de la respuesta): su botón dice «Copiada» */
  protected readonly ultimaCopiada = signal<'carta' | number | null>(null);
  protected readonly errorAccion = signal<string | null>(null);
  protected readonly operacion = computed(() => this.envios.operacionEn(this.envio().id));
  /** La hoja que se ve es la del envío actual: con una vieja no se puede decir que se envió */
  protected readonly alDia = computed(() => this.hoja()?.hashResumen === this.hashEnvio());
  protected readonly puedeActuar = computed(
    () =>
      this.acciones() &&
      this.alDia() &&
      this.envio().puedeDecirQueLaEnviaste &&
      !!this.hoja()?.puedeDecirQueLaEnviaste,
  );

  constructor() {
    effect((alLimpiar) => {
      const id = this.id();
      this.hashEnvio();
      this.intento();
      this.errorCarga.set(null);
      const peticion = this.envios.hoja(id).subscribe({
        next: (hoja) => this.hoja.set(hoja),
        error: (error: ErrorApi) => this.errorCarga.set(textoErrorPortal(error)),
      });
      alLimpiar(() => peticion.unsubscribe());
    });
  }

  /**
   * Desde el PC y fuera de la demo, con la solicitud pendiente: también se pueden pegar las preguntas.
   * Sin acciones (el móvil, la demo) se ven y se copian las últimas respuestas, si las hay
   */
  protected readonly conPreguntas = computed(
    () => !this.acciones() || this.envio().puedeDecirQueLaEnviaste,
  );

  protected volverACargar(): void {
    this.intento.update((n) => n + 1);
  }

  protected alEscribir(evento: Event): void {
    this.texto.set((evento.target as HTMLTextAreaElement).value);
  }

  protected async copiar(que: 'carta' | number, texto: string, hecho: string): Promise<void> {
    const copiado = await copiarAlPortapapeles(texto);
    this.ultimaCopiada.set(copiado ? que : null);
    const mensaje = copiado ? hecho : TEXTO_NO_COPIADO;
    this.copiado.update((antes) => anunciarOtraVez(antes, mensaje));
  }

  protected yaLaHeEnviado(): void {
    const hoja = this.hoja();
    if (!hoja || this.operacion() !== null) {
      return;
    }
    this.preguntarYHacer(confirmarYaEnviada(this.portal()), () =>
      this.envios.yaLaHeEnviado(this.envio(), hoja.hashResumen, this.texto()),
    );
  }

  protected descartar(): void {
    if (this.operacion() === null && this.envio().puedeCancelar) {
      this.preguntarYHacer(CONFIRMAR_DESCARTAR, () => this.envios.cancelar(this.envio()));
    }
  }

  private preguntarYHacer(datos: DatosConfirmacion, pedir: () => Observable<Envio>): void {
    confirmar(this.dialog, datos)
      .pipe(filter(Boolean), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.errorAccion.set(null);
        // Sin cancelar al destruirse: al acabar, el panel cambia y esta hoja desaparece
        pedir().subscribe({
          error: (error: ErrorApi) => {
            if (error.estado === 404) {
              this.avisos.error(TEXTO_SOLICITUD_YA_NO_EXISTE);
            } else if (!this.destroyRef.destroyed) {
              this.errorAccion.set(textoErrorPortal(error));
            }
          },
        });
      });
  }
}
