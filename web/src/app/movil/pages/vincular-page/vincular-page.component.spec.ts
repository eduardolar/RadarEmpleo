import { Location } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CLAVE_TOKEN_MOVIL, MovilService } from '../../services/movil.service';
import VincularPageComponent from './vincular-page.component';

@Component({ template: '' })
class InicioDePrueba {}

const VINCULADO = { id: 1, nombre: 'Móvil de prueba', token: 'codigo-de-acceso-nuevo' };

describe('VincularPageComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'vincular', component: VincularPageComponent },
          { path: 'inicio', component: InicioDePrueba },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  async function abrir(
    url: string,
  ): Promise<{ harness: RouterTestingHarness; pagina: HTMLElement }> {
    const harness = await RouterTestingHarness.create(url);
    return { harness, pagina: harness.routeNativeElement! };
  }

  it('borra el código de la barra, lo canjea y dice «Móvil vinculado»', async () => {
    const { harness, pagina } = await abrir('/vincular#c=codigo-del-qr');

    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/vincular');
    expect(TestBed.inject(Location).path(true)).toBe('/vincular');
    const anuncio = pagina.querySelector('[role="status"]')!;
    expect(anuncio.textContent).toContain('Vinculando este móvil…');

    const peticion = http.expectOne('/api/movil/canjear');
    expect(peticion.request.body).toEqual({ codigo: 'codigo-del-qr' });
    peticion.flush(VINCULADO);
    await harness.fixture.whenStable();

    expect(pagina.querySelector('h2')?.textContent).toContain('Móvil vinculado');
    // El mismo contenedor de antes, que no se ha quitado de la página: así el lector lo anuncia
    expect(pagina.querySelector('[role="status"]')).toBe(anuncio);
    expect(anuncio.textContent).toContain('Móvil vinculado. En el PC sale como «Móvil de prueba».');
    expect(pagina.querySelectorAll('[role="status"], [role="alert"]')).toHaveLength(1);
    expect(pagina.textContent).toContain('«Móvil de prueba»');
    expect(pagina.querySelector('a[href="/inicio"]')?.textContent).toContain('Ir a Inicio');
    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBe(VINCULADO.token);
    // Sin jerga: para la persona es un «código», nunca un «token»
    expect(pagina.textContent?.toLowerCase()).not.toContain('token');
  });

  it('si el código ya se ha usado, enseña el mensaje de la API sin «Volver a probar»', async () => {
    const { harness, pagina } = await abrir('/vincular#c=codigo-usado');

    http.expectOne('/api/movil/canjear').flush(
      {
        status: 409,
        detail:
          'Este código ya se ha usado. Pulsa «Vincular un móvil» en el PC y escanea el QR nuevo.',
        codigo: 'CodigoUsado',
      },
      { status: 409, statusText: 'Conflict' },
    );
    await harness.fixture.whenStable();

    expect(pagina.querySelector('[role="status"]')?.textContent).toContain(
      'No se ha podido vincular. Este código ya se ha usado.',
    );
    expect(pagina.querySelector('.text-error')?.textContent).toContain(
      'Este código ya se ha usado.',
    );
    expect(pagina.querySelector('button')).toBeNull();
    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBeNull();
  });

  it('sin conexión, «Volver a probar» repite el canje y, si sale bien, lleva el foco al resultado', async () => {
    const { harness, pagina } = await abrir('/vincular#c=codigo-del-qr');
    http.expectOne('/api/movil/canjear').error(new ProgressEvent('error'));
    await harness.fixture.whenStable();

    const boton = pagina.querySelector('button')!;
    expect(boton.textContent).toContain('Volver a probar');
    boton.click();
    await harness.fixture.whenStable();
    expect(boton.textContent).toContain('Volviendo a probar…');
    expect(boton.getAttribute('aria-disabled')).toBe('true');

    http.expectOne('/api/movil/canjear').flush(VINCULADO);
    await harness.fixture.whenStable();

    const titulo = pagina.querySelector('h2');
    expect(titulo?.textContent).toContain('Móvil vinculado');
    expect(document.activeElement).toBe(titulo);
  });

  it('tras un 429, deja «Volver a probar»', async () => {
    const { harness, pagina } = await abrir('/vincular#c=codigo-del-qr');
    http
      .expectOne('/api/movil/canjear')
      .flush(
        { status: 429, detail: 'Demasiados intentos seguidos. Espera un minuto.' },
        { status: 429, statusText: 'Too Many Requests' },
      );
    await harness.fixture.whenStable();

    expect(pagina.querySelector('button')?.textContent).toContain('Volver a probar');
  });

  it('con la página ya abierta, un QR nuevo escaneado también se canjea', async () => {
    const { harness, pagina } = await abrir('/vincular#c=codigo-viejo');
    http
      .expectOne('/api/movil/canjear')
      .flush(
        { status: 409, detail: 'Este código ha caducado.', codigo: 'CodigoCaducado' },
        { status: 409, statusText: 'Conflict' },
      );
    await harness.fixture.whenStable();

    await harness.navigateByUrl('/vincular#c=codigo-nuevo');
    await harness.fixture.whenStable();
    const peticion = http.expectOne('/api/movil/canjear');
    expect(peticion.request.body).toEqual({ codigo: 'codigo-nuevo' });
    peticion.flush(VINCULADO);
    await harness.fixture.whenStable();

    expect(TestBed.inject(Location).path(true)).toBe('/vincular');
    expect(pagina.querySelector('h2')?.textContent).toContain('Móvil vinculado');
  });

  it('si se vuelve a escanear un QR ya usado con el móvil vinculado, lo dice sin alarmas', async () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-guardado');
    const { harness, pagina } = await abrir('/vincular#c=codigo-usado');
    http
      .expectOne('/api/movil/canjear')
      .flush(
        { status: 409, detail: 'Este código ya se ha usado.', codigo: 'CodigoUsado' },
        { status: 409, statusText: 'Conflict' },
      );
    await harness.fixture.whenStable();

    expect(pagina.querySelector('h2')?.textContent).toContain('Este móvil ya está vinculado');
    expect(pagina.textContent).toContain('Ese QR ya no hace falta.');
    expect(pagina.querySelector('[role="status"]')?.textContent).toContain(
      'Este móvil ya está vinculado.',
    );
    expect(pagina.querySelector('.text-error')).toBeNull();
    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBe('codigo-guardado');
  });

  it('tras un 401, dice «Este móvil ya no está vinculado» y cómo volver a vincularlo', async () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-revocado');
    TestBed.inject(MovilService).olvidar('codigo-revocado');

    const { pagina } = await abrir('/vincular');

    expect(pagina.querySelector('h2')?.textContent).toContain('Este móvil ya no está vinculado');
    expect(pagina.textContent).toContain('pulsa «Vincular un móvil»');
  });

  it('sin código en la dirección ni guardado, explica cómo vincularlo y no llama a la API', async () => {
    const { pagina } = await abrir('/vincular');

    expect(pagina.querySelector('h2')?.textContent).toContain('Este móvil no está vinculado');
  });

  it('con el móvil ya vinculado y sin código, lo dice y enlaza a Inicio', async () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-guardado');

    const { pagina } = await abrir('/vincular');

    expect(pagina.querySelector('h2')?.textContent).toContain('Este móvil ya está vinculado');
    expect(pagina.querySelector('a[href="/inicio"]')).not.toBeNull();
  });
});
