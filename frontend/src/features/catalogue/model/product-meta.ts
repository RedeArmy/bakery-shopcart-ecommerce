import type { components } from '../../../shared/api/generated/schema';

type Product = components['schemas']['ProductDetail'];

const absolute = (url: string) => new URL(url, window.location.origin).href;

/** La descripción de una ficha para los buscadores, recortada a lo que suelen mostrar. */
export function productDescription(product: Product): string | undefined {
  const text = product.description?.trim();
  if (text === undefined || text === '') return undefined;
  return text.length <= 160 ? text : `${text.slice(0, 157).trimEnd()}…`;
}

/** El producto como lo describe schema.org: sus precios y si queda alguna existencia. */
export function productStructuredData(product: Product, images: readonly string[]): object {
  const prices = product.variants.map((variant) => Number(variant.price));
  const inStock = product.variants.some((variant) => (variant.available ?? 1) > 0);
  return {
    '@context': 'https://schema.org',
    '@type': 'Product',
    name: product.name,
    description: productDescription(product),
    category: product.categoryName,
    image: images.map(absolute),
    offers: {
      '@type': 'AggregateOffer',
      priceCurrency: 'GTQ',
      lowPrice: Math.min(...prices).toFixed(2),
      highPrice: Math.max(...prices).toFixed(2),
      offerCount: prices.length,
      availability: `https://schema.org/${inStock ? 'InStock' : 'OutOfStock'}`,
      url: absolute(`/catalogue/${String(product.idProduct)}`),
    },
  };
}
