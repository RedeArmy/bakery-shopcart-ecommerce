import { createReadStream } from 'node:fs';
import { mkdir, readdir, rm, stat, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import type { Readable } from 'node:stream';

/** Puerto del almacenamiento de archivos privados (comprobantes): el disco hoy, otro adaptador mañana (ADR-0018). */
export interface FileStoragePort {
  save(key: string, data: Buffer): Promise<void>;
  open(key: string): Readable;
  remove(key: string): Promise<void>;
}

/** Lo que además necesita la limpieza de huérfanos: saber qué archivos llevan tiempo guardados. */
export interface SweptStorage extends FileStoragePort {
  listOlderThan(cutoff: Date): Promise<string[]>;
}

// Solo claves con forma de UUID: el nombre que elige el cliente jamás forma parte de una ruta del disco
const STORAGE_KEY = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export function createLocalDiskStorage(directory: string): SweptStorage {
  const pathOf = (key: string): string => {
    if (!STORAGE_KEY.test(key)) throw new TypeError('Invalid storage key');
    return join(directory, key);
  };
  return {
    async save(key, data) {
      const path = pathOf(key);
      await mkdir(directory, { recursive: true });
      // wx: nunca sobrescribe un archivo existente
      await writeFile(path, data, { flag: 'wx', mode: 0o600 });
    },
    open: (key) => createReadStream(pathOf(key)),
    // force: borrar lo que no existe no es un error (compensación tras un fallo de la base de datos)
    remove: (key) => rm(pathOf(key), { force: true }),
    async listOlderThan(cutoff) {
      // Sin directorio todavía no hay archivos; y lo que no tenga forma de clave no es nuestro y no se toca
      const names = await readdir(directory).catch((error: unknown) => {
        if ((error as NodeJS.ErrnoException).code === 'ENOENT') return [];
        throw error;
      });
      const found = await Promise.all(
        names
          .filter((name) => STORAGE_KEY.test(name))
          .map(async (name) => ((await stat(pathOf(name))).mtime < cutoff ? [name] : [])),
      );
      return found.flat();
    },
  };
}
