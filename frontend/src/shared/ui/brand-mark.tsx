/**
 * Las dos piezas del logotipo que se sirven desde `public/brand`: el emblema (con el nombre en el anillo, para tamaños
 * grandes) y el símbolo pequeño (azul liso, para tamaños reducidos). Son SVG, así que escalan sin perder nitidez.
 */
const SOURCES = {
  emblem: '/brand/luca-emblem.svg',
  symbol: '/brand/luca-symbol.svg',
} as const;

export function BrandMark({
  variant,
  className,
  label = '',
}: Readonly<{
  variant: keyof typeof SOURCES;
  className?: string;
  /** Texto alternativo; vacío cuando el nombre ya está escrito al lado y la imagen es solo adorno. */
  label?: string;
}>) {
  return (
    <img
      src={SOURCES[variant]}
      alt={label}
      // El logotipo es cuadrado: reservar su espacio evita que la página salte al cargar
      width={240}
      height={240}
      className={className}
      decoding="async"
    />
  );
}
