/** El valor de un enlace del correo: viaja en el fragmento (#token=), que el navegador no envía a ningún servidor. */
export const linkToken = (hash: string): string => {
  const token = new URLSearchParams(hash.replace(/^#/, '')).get('token') ?? '';
  // Un enlace cortado o alterado no se envía: la pantalla dice que no sirve, en vez de «revise el formulario»
  return /^[0-9a-f]{64}$/.test(token) ? token : '';
};
