import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TextoMarkdown } from './texto-markdown';

describe('TextoMarkdown', () => {
  let fixture: ComponentFixture<TextoMarkdown>;

  function pintar(markdown: string | null, saltosDeLinea = false): HTMLElement {
    fixture = TestBed.createComponent(TextoMarkdown);
    fixture.componentRef.setInput('markdown', markdown);
    fixture.componentRef.setInput('saltosDeLinea', saltosDeLinea);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('pinta el Markdown como HTML', () => {
    const elemento = pintar('- **Acme — Backend** remoto');

    expect(elemento.querySelector('li strong')?.textContent).toBe('Acme — Backend');
  });

  it('el saneado de Angular deja target y rel en los enlaces', () => {
    const enlace = pintar('Mira https://ejemplo.com/o/1').querySelector('a')!;

    expect(enlace.getAttribute('href')).toBe('https://ejemplo.com/o/1');
    expect(enlace.getAttribute('target')).toBe('_blank');
    expect(enlace.getAttribute('rel')).toBe('noopener noreferrer');
  });

  it('quita lo que no es seguro', () => {
    const elemento = pintar(
      '<script>alert(1)</script><img src="x" onerror="alert(2)"> [x](javascript:alert(3))',
    );

    expect(elemento.querySelector('script')).toBeNull();
    expect(elemento.querySelector('img')).toBeNull();
    expect(elemento.innerHTML).not.toContain('onerror');
    expect(elemento.querySelector('a')?.getAttribute('href') ?? '').not.toMatch(/^javascript:/);
  });

  it('no pinta imágenes: una remota se queda en un enlace', () => {
    const elemento = pintar(
      '![logo](https://espia.example/p.png)\n\n<img src="https://espia.example/q.png">',
    );

    expect(elemento.querySelector('img')).toBeNull();
    const enlaces = [...elemento.querySelectorAll('a')].map((a) => a.getAttribute('href'));
    expect(enlaces).toEqual(['https://espia.example/p.png', 'https://espia.example/q.png']);
    expect(elemento.textContent).toContain('Imagen: logo');
  });

  it('con saltosDeLinea, un texto de varias líneas conserva sus saltos', () => {
    expect(pintar('Una\nDos').querySelector('br')).toBeNull();
    expect(pintar('Una\nDos', true).querySelectorAll('br')).toHaveLength(1);
  });

  it('un enlace search-ms: o ms-word: se queda en texto', () => {
    const elemento = pintar(
      '[uno](search-ms:query=cv) <a href="ms-word:ofe|u|https://otro.example/cv.docx">dos</a>',
    );

    expect(elemento.querySelector('a')).toBeNull();
    expect(elemento.textContent).toContain('uno dos');
  });

  it('con escaparHtml, el HTML de un informe queda escrito', () => {
    fixture = TestBed.createComponent(TextoMarkdown);
    fixture.componentRef.setInput('markdown', 'Mira <b>esto</b>');
    fixture.componentRef.setInput('escaparHtml', true);
    fixture.detectChanges();
    const elemento = fixture.nativeElement as HTMLElement;

    expect(elemento.querySelector('b')).toBeNull();
    expect(elemento.textContent).toContain('Mira <b>esto</b>');
  });

  it('sin texto no pinta nada', () => {
    expect(pintar(null).textContent?.trim()).toBe('');
  });
});
