import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AvisosPreparacionService } from '../../../preparaciones/services/avisos-preparacion.service';
import LayoutPageComponent from './layout-page.component';

describe('LayoutPageComponent', () => {
  let creado: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    creado = vi.fn(() => ({}));
    TestBed.configureTestingModule({
      imports: [LayoutPageComponent],
      providers: [
        provideRouter([]),
        // El de verdad se suscribe a las preparaciones: aquí solo importa que se cree
        { provide: AvisosPreparacionService, useFactory: creado },
      ],
    });
  });

  it('crea el aviso de las preparaciones al arrancar, una sola vez', async () => {
    const fixture = TestBed.createComponent(LayoutPageComponent);
    fixture.detectChanges();

    await vi.waitFor(() => expect(creado).toHaveBeenCalledTimes(1));
    fixture.destroy();
  });

  it('si el layout ya no está cuando llega el trozo, no lo crea (ni falla)', async () => {
    const fixture = TestBed.createComponent(LayoutPageComponent);
    fixture.destroy();

    await import('../../../preparaciones/services/avisos-preparacion.service');
    await new Promise((resolver) => setTimeout(resolver));

    expect(creado).not.toHaveBeenCalled();
  });
});
