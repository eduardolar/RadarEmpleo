import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { environment } from '../../../environments/environment';
import { EstadoConexionApi, SistemaInfo } from '../interfaces/sistema-info.interface';
import { DatosSinConexionService } from './datos-sin-conexion.service';

@Injectable({ providedIn: 'root' })
export class SistemaService {
  private readonly http = inject(HttpClient);
  private readonly datosSinConexion = inject(DatosSinConexionService);

  private readonly _info = signal<SistemaInfo | null>(null);
  readonly info = this._info.asReadonly();
  /**
   * En la demo solo son de solo lectura las preparaciones, los documentos, la importación, el correo y
   * las propuestas del perfil: allí no se enseñan los botones que cambian algo. Las candidaturas, sus
   * notas y el texto de la oferta sí se pueden mover y editar
   */
  readonly demo = computed(() => this._info()?.modo === 'Demo');

  private readonly _estado = signal<EstadoConexionApi>('comprobando');
  readonly estado = this._estado.asReadonly();
  private peticion?: Subscription;

  /** Pide el modo, los agentes y la versión a la API. Si falla, el estado pasa a «sin-conexion» */
  cargarInfo(): void {
    this._estado.set('comprobando');
    // La respuesta de una pregunta anterior no puede pisar la de esta
    this.peticion?.unsubscribe();
    this.peticion = this.http.get<SistemaInfo>(`${environment.apiUrl}/api/sistema/info`).subscribe({
      next: (info) => {
        this._info.set(info);
        this._estado.set('conectada');
        this.datosSinConexion.apuntarRespuesta();
      },
      error: () => {
        this._info.set(null);
        this._estado.set('sin-conexion');
      },
    });
  }

  /**
   * Como cargarInfo, pero no repite la petición si la API ya respondió (p. ej. al volver a Hoy) ni si
   * la pregunta sigue en el aire (el aviso de las preparaciones también pregunta al arrancar)
   */
  cargarInfoSiFalta(): void {
    if (this._estado() !== 'conectada' && this.peticion?.closed !== false) {
      this.cargarInfo();
    }
  }
}
