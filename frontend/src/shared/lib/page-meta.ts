import { useEffect } from 'react';

const SHOP = "Luca's Bakery";

/** El título y la descripción que trae index.html: los del inicio y los de reserva. */
const initial = {
  title: document.title,
  description: document.querySelector('meta[name="description"]')?.getAttribute('content') ?? '',
};

export interface PageMeta {
  /** Sin título, la pantalla se queda con el de la tienda. */
  title?: string | undefined;
  description?: string | undefined;
  /** Las pantallas de una cuenta, del pago y de la administración no se indexan. */
  noindex?: boolean | undefined;
}

function headElement<T extends Element>(selector: string, create: () => T): T {
  const found = document.head.querySelector<T>(selector);
  if (found !== null) return found;
  const element = create();
  document.head.append(element);
  return element;
}

function metaElement(name: string) {
  return headElement(`meta[name="${name}"]`, () => {
    const meta = document.createElement('meta');
    meta.name = name;
    return meta;
  });
}

export function applyPageMeta({ title, description, noindex = false }: PageMeta) {
  document.title = title === undefined ? initial.title : `${title} | ${SHOP}`;
  metaElement('description').setAttribute('content', description ?? initial.description);
  metaElement('robots').setAttribute('content', noindex ? 'noindex' : 'index, follow');
  headElement('link[rel="canonical"]', () => {
    const link = document.createElement('link');
    link.rel = 'canonical';
    return link;
  }).setAttribute('href', `${window.location.origin}${window.location.pathname}`);
}

/** Datos estructurados de la página para los buscadores (JSON-LD); se retiran al salir de ella. */
export function useStructuredData(data: object | null) {
  const json = data === null ? null : JSON.stringify(data);
  useEffect(() => {
    if (json === null) return undefined;
    const script = document.createElement('script');
    script.type = 'application/ld+json';
    script.textContent = json;
    document.head.append(script);
    return () => {
      script.remove();
    };
  }, [json]);
}
