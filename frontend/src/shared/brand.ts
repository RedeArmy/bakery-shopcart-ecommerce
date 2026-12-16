/** Datos del negocio que no son texto traducible: los canales por donde se le escribe a Luca's Bakery. */
const WHATSAPP_NUMBER = '50255547774';
const INSTAGRAM_HANDLE = 'lucas._bakery';

export const BRAND = {
  /** Como se muestra el número (Guatemala, sin prefijo de país) */
  phoneLabel: '5554 7774',
  instagramLabel: `@${INSTAGRAM_HANDLE}`,
  facebookUrl: 'https://www.facebook.com/LucasBakery',
  instagramUrl: `https://www.instagram.com/${INSTAGRAM_HANDLE}/`,
} as const;

/** Enlace de WhatsApp con el mensaje ya escrito; el texto lo pone quien lo llama porque es de la interfaz. */
export function whatsappUrl(message: string): string {
  return `https://wa.me/${WHATSAPP_NUMBER}?text=${encodeURIComponent(message)}`;
}
