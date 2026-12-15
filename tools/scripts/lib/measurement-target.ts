import { isAbsolute, relative, resolve, sep } from 'node:path';

const LOCAL_HOSTS = new Set(['localhost', '127.0.0.1', '[::1]']);
// 169.254.0.0/16: direcciones de enlace local, entre ellas el servicio de metadatos de las nubes
const LINK_LOCAL_PREFIX = '169.254.';

/**
 * Valida el destino de una medición. Por defecto solo admite el equipo local: una medición lanza cientos de peticiones y crea
 * pedidos, y apuntarla por error a un servicio ajeno (o a una dirección interna) no debe ser posible sin pedirlo. Con
 * allowRemote se admite otro servidor http(s), nunca el de metadatos. Devuelve solo el origen: toda ruta se construye después.
 */
export function parseTarget(raw: string, allowRemote: boolean): URL {
  let url: URL;
  try {
    url = new URL(raw);
  } catch {
    throw new Error(`"${raw}" is not an absolute http or https address.`);
  }
  if (url.protocol !== 'http:' && url.protocol !== 'https:') {
    throw new Error(`Only http and https addresses are accepted, not ${url.protocol}`);
  }
  if (url.username !== '' || url.password !== '') {
    throw new Error('The address must not carry credentials.');
  }
  if (url.hostname.startsWith(LINK_LOCAL_PREFIX)) {
    throw new Error('Link-local addresses (cloud metadata services) are never measured.');
  }
  if (!allowRemote && !LOCAL_HOSTS.has(url.hostname)) {
    throw new Error(
      `${url.hostname} is not a local address: pass --allow-remote to measure another server on purpose.`,
    );
  }
  return new URL(url.origin);
}

/** Ruta de salida: un archivo .json dentro del directorio de trabajo, para que un argumento no escriba donde no debe. */
export function safeOutputPath(path: string, workingDirectory: string): string {
  const resolved = resolve(workingDirectory, path);
  const fromRoot = relative(workingDirectory, resolved);
  if (
    fromRoot === '' ||
    fromRoot === '..' ||
    fromRoot.startsWith(`..${sep}`) ||
    isAbsolute(fromRoot)
  ) {
    throw new Error('The output file must be inside the working directory.');
  }
  if (!resolved.endsWith('.json'))
    throw new Error('The output file must have the .json extension.');
  return resolved;
}
