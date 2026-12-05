import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, Injectable } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { CARGAR_AVISOS_PREPARACION } from '../../utils/cargar-avisos-preparacion';
import LayoutPageComponent from './layout-page.component';

@Component({ template: '' })
class Pagina {}

describe('LayoutPageComponent', () => {
  let creado: () => void;
  let cargar: ReturnType<typeof vi.fn>;

  /** Hace de AvisosPreparacionService: aquí solo importa cuándo se crea */
  @Injectable({ providedIn: 'root' })
  class AvisosDePrueba {
    constructor() {
      creado();
    }
  }

  beforeEach(() => {
    creado = vi.fn<() => void>();
    cargar = vi.fn(() => Promise.resolve(AvisosDePrueba));
    TestBed.configureTestingModule({
      imports: [LayoutPageComponent],
      providers: [
        provideRouter([{ path: '**', component: Pagina }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: CARGAR_AVISOS_PREPARACION, useValue: cargar },
      ],
    });
  });

  /** Deja pasar las promesas ya resueltas */
  const vueltas = () => new Promise((resolver) => setTimeout(resolver));

  it('crea el aviso de las preparaciones al arrancar, una sola vez', async () => {
    const fixture = TestBed.createComponent(LayoutPageComponent);
    fixture.detectChanges();
    await vueltas();
    await TestBed.inject(Router).navigateByUrl('/tablero');
    await vueltas();

    expect(cargar).toHaveBeenCalledTimes(1);
    expect(creado).toHaveBeenCalledTimes(1);
    fixture.destroy();
  });

  it('si el layout ya no está cuando llega el trozo, no lo crea (ni falla)', async () => {
    const fixture = TestBed.createComponent(LayoutPageComponent);
    fixture.destroy();
    await vueltas();

    expect(cargar).toHaveBeenCalledTimes(1);
    expect(creado).not.toHaveBeenCalled();
  });

  it('si la descarga falla, la vuelve a pedir al navegar y, cargado, ya no lo pide más', async () => {
    cargar.mockReturnValueOnce(Promise.reject(new Error('Sin conexión')));
    const router = TestBed.inject(Router);
    const fixture = TestBed.createComponent(LayoutPageComponent);
    fixture.detectChanges();
    await vueltas();
    expect(creado).not.toHaveBeenCalled();

    await router.navigateByUrl('/tablero');
    await vueltas();
    expect(cargar).toHaveBeenCalledTimes(2);
    expect(creado).toHaveBeenCalledTimes(1);

    await router.navigateByUrl('/inicio');
    await vueltas();
    expect(cargar).toHaveBeenCalledTimes(2);
    expect(creado).toHaveBeenCalledTimes(1);
    fixture.destroy();
  });

  it('en modo Demo enseña el aviso fijo de la demo, antes del contenido', async () => {
    const fixture = TestBed.createComponent(LayoutPageComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/sistema/info')
      .flush(crearSistemaInfo({ modo: 'Demo' }));
    await fixture.whenStable();

    const raiz = fixture.nativeElement as HTMLElement;
    const aviso = raiz.querySelector('aside[aria-label="Aviso de la demo"]');
    expect(aviso?.textContent).toContain('Demo con datos inventados: se restablece cada hora.');
    // Antes de <main>: el lector de pantalla lo lee al empezar y no tapa la barra de abajo
    const principal = raiz.querySelector('main');
    expect(
      aviso &&
        principal &&
        aviso.compareDocumentPosition(principal) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    fixture.destroy();
  });

  it('en modo Local no hay aviso de la demo', async () => {
    const fixture = TestBed.createComponent(LayoutPageComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).querySelector('aside')).toBeNull();
    fixture.destroy();
  });
});
