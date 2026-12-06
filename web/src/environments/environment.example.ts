// Plantilla con todas las opciones. Copia este archivo como environment.ts o environment.development.ts
// solo si necesitas apuntar a una API en otra dirección.
// apiUrl va sin barra final. Vacía = la misma dirección que la web: en ng serve, proxy.conf.json
// manda /api y /health a http://localhost:5180; en producción la API sirve la web desde wwwroot.
//
// El código de acceso del móvil (cabecera X-Radar-Token) NUNCA va aquí: estos archivos acaban en el
// repositorio y dentro del build. El móvil lo consigue al escanear el QR de «Vincular un móvil» en
// Ajustes del PC (página /vincular) y lo guarda en su localStorage; el interceptor
// core/interceptors/token-movil.interceptor.ts lo pone solo en las peticiones a esta API (F12).
export const environment = {
  production: true,

  apiUrl: '',
};
