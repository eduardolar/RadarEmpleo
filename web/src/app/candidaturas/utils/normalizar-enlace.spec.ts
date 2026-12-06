import { FormControl } from '@angular/forms';
import {
  enlaceHttps,
  enlaceWeb,
  idOfertaLinkedIn,
  mismaOferta,
  normalizarEnlace,
} from './normalizar-enlace';

describe('normalizarEnlace', () => {
  it('deja como está lo que ya es una dirección web', () => {
    expect(normalizarEnlace('https://www.linkedin.com/jobs/1')).toBe(
      'https://www.linkedin.com/jobs/1',
    );
    expect(normalizarEnlace('http://acme.com')).toBe('http://acme.com');
    expect(normalizarEnlace('HTTPS://ACME.COM/x')).toBe('HTTPS://ACME.COM/x');
    expect(normalizarEnlace('https://intranet/empleo')).toBe('https://intranet/empleo');
  });

  it('quita los espacios de los extremos', () => {
    expect(normalizarEnlace('  https://acme.com  ')).toBe('https://acme.com');
  });

  it('pone https:// a lo que no trae esquema', () => {
    expect(normalizarEnlace('www.linkedin.com/jobs/1')).toBe('https://www.linkedin.com/jobs/1');
    expect(normalizarEnlace('acme.com')).toBe('https://acme.com');
    expect(normalizarEnlace('acme.com:8080/empleo')).toBe('https://acme.com:8080/empleo');
    expect(normalizarEnlace('//acme.com/empleo')).toBe('https://acme.com/empleo');
  });

  it('un campo vacío no es un error', () => {
    expect(normalizarEnlace('')).toBe('');
    expect(normalizarEnlace('   ')).toBe('');
    expect(normalizarEnlace(null)).toBe('');
    expect(normalizarEnlace(undefined)).toBe('');
  });

  it('rechaza otros esquemas', () => {
    expect(normalizarEnlace('mailto:rrhh@acme.example')).toBeNull();
    expect(normalizarEnlace('javascript:alert(1)')).toBeNull();
    expect(normalizarEnlace('ftp://acme.com/oferta')).toBeNull();
    expect(normalizarEnlace('tel:600123123')).toBeNull();
  });

  it('rechaza lo que no es una dirección', () => {
    expect(normalizarEnlace('no es un enlace')).toBeNull();
    expect(normalizarEnlace('oferta')).toBeNull();
    expect(normalizarEnlace('https://')).toBeNull();
  });
});

describe('enlaceWeb', () => {
  it('da error solo si lo escrito no se puede convertir en una dirección web', () => {
    expect(enlaceWeb(new FormControl('mailto:a@b.example'))).toEqual({ enlaceWeb: true });
    expect(enlaceWeb(new FormControl('www.acme.com'))).toBeNull();
    expect(enlaceWeb(new FormControl(''))).toBeNull();
  });
});

describe('mismaOferta', () => {
  it('compara como la API: sin esquema, sin la barra final y sin mayúsculas', () => {
    expect(mismaOferta('https://acme.com/oferta/1', 'acme.com/Oferta/1/')).toBe(true);
    expect(mismaOferta('http://acme.com/oferta/1', 'https://acme.com/oferta/1')).toBe(true);
    expect(mismaOferta('https://acme.com/oferta/1', 'https://acme.com/oferta/2')).toBe(false);
    expect(mismaOferta(null, '')).toBe(true);
    expect(mismaOferta('https://acme.com/oferta/1', '')).toBe(false);
  });

  it('dos enlaces de LinkedIn con el mismo número de oferta son la misma', () => {
    expect(
      mismaOferta(
        'https://www.linkedin.com/jobs/view/dev-angular-at-acme-4012345678/?trk=abc',
        'https://es.linkedin.com/jobs/search/?currentJobId=4012345678',
      ),
    ).toBe(true);
    expect(
      mismaOferta(
        'https://www.linkedin.com/jobs/view/4012345678',
        'https://www.linkedin.com/jobs/view/4099999999',
      ),
    ).toBe(false);
  });
});

// Los mismos casos que LinkedIn.IdOferta de la API: si no coinciden, el aviso del formulario mentiría
describe('idOfertaLinkedIn', () => {
  it.each([
    ['https://www.linkedin.com/jobs/view/4012345678', '4012345678'],
    ['https://www.linkedin.com/jobs/view/dev-angular-at-acme-4012345678/?trk=x', '4012345678'],
    ['linkedin.com/jobs/view/4012345678', '4012345678'],
    ['https://es.linkedin.com/comm/jobs/view/4012345678', '4012345678'],
    ['https://www.linkedin.com/jobs/search/?currentJobId=4012345678&keywords=a', '4012345678'],
    [
      'https://www.linkedin.com/jobs/collections/recommended/?CURRENTJOBID=4012345678',
      '4012345678',
    ],
    ['https://www.linkedin.com/jobs/view/123456', '123456'],
  ])('%s → %s', (enlace, id) => {
    expect(idOfertaLinkedIn(enlace)).toBe(id);
  });

  it.each([
    ['id de menos de 6 cifras', 'https://www.linkedin.com/jobs/view/12345'],
    ['id de más de 20 cifras', `https://www.linkedin.com/jobs/view/${'1'.repeat(21)}`],
    ['/jobs/view que no va al principio', 'https://www.linkedin.com/x/jobs/view/4012345678'],
    ['/comm que no va al principio', 'https://www.linkedin.com/x/comm/jobs/view/4012345678'],
    ['más de un tramo delante del id', 'https://www.linkedin.com/jobs/view/a/4012345678'],
    ['currentJobId fuera de /jobs', 'https://www.linkedin.com/feed/?currentJobId=4012345678'],
    [
      'currentJobId que no son solo cifras',
      'https://www.linkedin.com/jobs/search/?currentJobId=40123x',
    ],
    ['otro puerto', 'https://www.linkedin.com:8443/jobs/view/4012345678'],
    ['usuario en la URL', 'https://yo:@www.linkedin.com/jobs/view/4012345678'],
    ['otro dominio que acaba igual', 'https://notlinkedin.com/jobs/view/4012345678'],
    ['linkedin.com como subdominio de otro', 'https://linkedin.com.acme.com/jobs/view/4012345678'],
    ['sin enlace', ''],
    ['algo que no es una dirección', 'mailto:a@linkedin.example'],
  ])('%s → null', (_caso, enlace) => {
    expect(idOfertaLinkedIn(enlace)).toBeNull();
  });

  it('el puerto normal escrito no cuenta como otro puerto', () => {
    expect(idOfertaLinkedIn('https://www.linkedin.com:443/jobs/view/4012345678')).toBe(
      '4012345678',
    );
  });
});

describe('enlaceHttps', () => {
  it('solo da los https, normalizados', () => {
    expect(enlaceHttps('https://www.acme.example/oferta')).toBe('https://www.acme.example/oferta');
    expect(enlaceHttps('www.acme.example/oferta')).toBe('https://www.acme.example/oferta');
    expect(enlaceHttps('http://www.acme.example/oferta')).toBeNull();
    expect(enlaceHttps('javascript:alert(1)')).toBeNull();
    expect(enlaceHttps(null)).toBeNull();
  });
});
