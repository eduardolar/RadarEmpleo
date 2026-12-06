import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { conErrorApi } from '../../core/utils/error-api';
import { MovilVinculado } from '../interfaces/movil.interface';

export const CLAVE_TOKEN_MOVIL = 'radar-empleo.movil-token';

/**
 * El código de acceso de este móvil (F12), guardado en el dispositivo. En el PC no hay ninguno y las
 * peticiones salen como siempre
 */
@Injectable({ providedIn: 'root' })
export class MovilService {
  private readonly http = inject(HttpClient);

  private readonly _token = signal<string | null>(leerToken());
  readonly token = this._token.asReadonly();
  readonly vinculado = computed(() => this._token() !== null);

  /** El PC ha dejado de aceptar el código guardado: la página de vincular lo explica */
  private readonly _desvinculado = signal(false);
  readonly desvinculado = this._desvinculado.asReadonly();

  /** Canjea el código del QR. Bien: guarda el código de acceso que devuelve la API */
  canjear(codigo: string): Observable<MovilVinculado> {
    return this.http
      .post<MovilVinculado>(`${environment.apiUrl}/api/movil/canjear`, { codigo })
      .pipe(
        conErrorApi(),
        tap((vinculado) => {
          guardarToken(vinculado.token);
          this._token.set(vinculado.token);
          this._desvinculado.set(false);
        }),
      );
  }

  /**
   * La API ha contestado «no vinculado» a una petición que llevaba `tokenEnviado`. Solo se borra si
   * sigue siendo el guardado: una respuesta tardía con el código viejo no puede borrar el de un
   * vínculo recién hecho
   */
  olvidar(tokenEnviado: string | null): void {
    if (tokenEnviado === null || tokenEnviado !== this._token()) {
      return;
    }
    borrarToken();
    this._token.set(null);
    this._desvinculado.set(true);
  }
}

function leerToken(): string | null {
  try {
    const valor = localStorage.getItem(CLAVE_TOKEN_MOVIL);
    return valor !== null && valor.trim() !== '' ? valor : null;
  } catch {
    return null;
  }
}

function guardarToken(token: string): void {
  try {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, token);
  } catch {
    // Sin almacenamiento (modo privado estricto) el vínculo dura hasta cerrar la pestaña
  }
}

function borrarToken(): void {
  try {
    localStorage.removeItem(CLAVE_TOKEN_MOVIL);
  } catch {
    // Sin almacenamiento no había nada guardado
  }
}
