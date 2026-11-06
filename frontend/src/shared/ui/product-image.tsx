import { Treat, treatKind } from './illustrations';

// Fondos pastel que rotan de forma estable según el nombre, para que dos productos vecinos no se vean iguales
const BACKGROUNDS = ['bg-butter', 'bg-blush', 'bg-pistachio', 'bg-sky', 'bg-caramel'] as const;

const hash = (text: string): number => {
  let total = 7;
  for (let index = 0; index < text.length; index += 1) {
    total = (total * 31 + text.charCodeAt(index)) % 9973;
  }
  return total;
};

/**
 * Foto del producto o, mientras no la haya, una ilustración pastel que mantiene la proporción de la tarjeta.
 * `category` ayuda a elegir el dibujo (cupcake, galleta, pan…).
 */
export function ProductImage({
  url,
  name,
  category,
  className = '',
}: Readonly<{
  url: string | null | undefined;
  name: string;
  category?: string | null | undefined;
  className?: string;
}>) {
  const background = BACKGROUNDS[hash(name) % BACKGROUNDS.length];
  return (
    <div
      className={`relative aspect-[4/3] overflow-hidden rounded-card border-2 border-stone-900 ${background} ${className}`.trim()}
    >
      {url ? (
        <img src={url} alt={name} loading="lazy" className="size-full object-cover" />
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
