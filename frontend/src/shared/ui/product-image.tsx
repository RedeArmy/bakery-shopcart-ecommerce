import { Treat, treatKind } from './illustrations';

// Fondos pastel que rotan de forma estable según el nombre, para que dos productos vecinos no se vean iguales
const BACKGROUNDS = ['bg-butter', 'bg-blush', 'bg-pistachio', 'bg-sky', 'bg-caramel'] as const;

const hash = (text: string): number => {
  let total = 7;
  for (let index = 0; index < text.length; index += 1) {
    total = (total * 31 + (text.codePointAt(index) ?? 0)) % 9973;
  }
  return total;
};

// Las fotos subidas desde el panel tienen tres anchos; cualquier otra dirección se usa tal cual
const UPLOADED = /^(\/api\/v1\/catalogue\/images\/[0-9a-f-]{36})\/medium$/;

/** El otro tamaño de una foto subida; una dirección que no es de las subidas se queda como está. */
export const photoSize = (url: string, size: 'small' | 'medium' | 'large'): string => {
  const base = UPLOADED.exec(url)?.[1];
  return base === undefined ? url : `${base}/${size}`;
};

const responsive = (url: string): string | undefined => {
  const base = UPLOADED.exec(url)?.[1];
  return base === undefined
    ? undefined
    : `${base}/small 320w, ${base}/medium 800w, ${base}/large 1600w`;
};

/**
 * Foto del producto o, mientras no la haya, una ilustración pastel que mantiene la proporción de la tarjeta.
 * `category` ayuda a elegir el dibujo (cupcake, galleta, pan…).
 */
export function ProductImage({
  url,
  name,
  category,
  alt,
  sizes = '(min-width: 1024px) 25vw, 50vw',
  className = '',
}: Readonly<{
  url: string | null | undefined;
  name: string;
  category?: string | null;
  alt?: string | null;
  /** Cuánto ocupa en pantalla, para que el navegador elija el ancho */
  sizes?: string;
  className?: string;
}>) {
  const background = BACKGROUNDS[hash(name) % BACKGROUNDS.length];
  return (
    <div
      className={`relative aspect-[4/3] overflow-hidden rounded-card border-2 border-stone-900 ${background} ${className}`.trim()}
    >
      {url ? (
        <img
          src={url}
          srcSet={responsive(url)}
          sizes={responsive(url) === undefined ? undefined : sizes}
          alt={alt ?? name}
          loading="lazy"
          className="size-full object-cover"
        />
      ) : (
        <div className="grid size-full place-items-center p-4">
          <Treat
            kind={treatKind(name, category)}
            className="size-full max-h-44 transition-transform duration-300 group-hover:-rotate-3 group-hover:scale-105"
          />
        </div>
      )}
    </div>
  );
}
