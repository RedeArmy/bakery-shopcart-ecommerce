/** El valor de un enlace del correo: viaja en el fragmento (#token=), que el navegador no envía a ningún servidor. */
export const linkToken = (hash: string): string =>
  new URLSearchParams(hash.replace(/^#/, '')).get('token') ?? '';
