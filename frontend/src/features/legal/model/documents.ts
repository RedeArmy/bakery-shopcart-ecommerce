// Textos en español: no se revisan con el diccionario
// cspell:disable
// Los textos legales van aquí y no en las traducciones: se publican y versionan como documentos completos.
// BORRADOR: faltan los datos del negocio (entre corchetes) y la revisión de quien conozca la ley guatemalteca.

export interface LegalSection {
  heading: string;
  paragraphs: readonly string[];
}

export interface LegalDocument {
  title: string;
  sections: readonly LegalSection[];
}

const BUSINESS = '[NOMBRE LEGAL DEL NEGOCIO], NIT [NIT], con domicilio en [DIRECCIÓN]';
const CONTACT = 'por WhatsApp al +502 5554 7774 o al correo [CORREO DE CONTACTO]';

export const LEGAL_DOCUMENTS = {
  terms: {
    title: 'Términos y condiciones',
    sections: [
      {
        heading: 'Quién vende',
        paragraphs: [`Esta tienda es de Luca's Bakery: ${BUSINESS}.`],
      },
      {
        heading: 'Pedidos',
        paragraphs: [
          'Todo se prepara por encargo. El pedido queda en firme cuando confirmamos su pago; mientras tanto se puede cancelar sin costo.',
          'La fecha de entrega es la que la tienda indica al confirmar el pedido. Puede recoger en una sucursal o recibirlo a domicilio, sin costo de envío.',
          'Revise que los datos de entrega y la dedicatoria estén correctos: el producto se prepara con lo que usted escriba.',
        ],
      },
      {
        heading: 'Precios y pagos',
        paragraphs: [
          'Los precios están en quetzales e incluyen IVA. El total que ve antes de confirmar es el que paga.',
          'Se puede pagar con las formas que la tienda ofrece en cada momento. Los datos de su tarjeta los recibe el proveedor de pagos; la tienda no los guarda.',
        ],
      },
      {
        heading: 'Alergias',
        paragraphs: [
          'Nuestros productos se preparan en una cocina donde se usan gluten, huevo, lácteos y frutos secos. Si tiene alergias, consúltenos antes de pedir.',
        ],
      },
      {
        heading: 'Sus derechos',
        paragraphs: [
          'Nada de lo escrito aquí limita los derechos que le reconoce la Ley de Protección al Consumidor y Usuario (Decreto 06-2003).',
        ],
      },
    ],
  },
  privacy: {
    title: 'Privacidad',
    sections: [
      {
        heading: 'Quién trata sus datos',
        paragraphs: [`${BUSINESS}. Puede escribirnos ${CONTACT}.`],
      },
      {
        heading: 'Qué datos y para qué',
        paragraphs: [
          'Nombre, correo y teléfono, para atender su pedido y avisarle cómo va.',
          'Direcciones de entrega, notas y dedicatorias, para prepararlo y entregarlo.',
          'Referencias y comprobantes de depósito, para confirmar el pago.',
          'No vendemos sus datos ni los usamos para publicidad.',
        ],
      },
      {
        heading: 'Quién más los recibe',
        paragraphs: [
          'Los proveedores que hacen funcionar la tienda: alojamiento, almacenamiento de archivos, envío de correos y cobro con tarjeta. Algunos pueden estar fuera de Guatemala.',
          'Al crear o cambiar una contraseña comprobamos que no aparezca en filtraciones conocidas; para eso se envía solo una parte de su resumen cifrado, nunca la contraseña.',
        ],
      },
      {
        heading: 'Cuánto tiempo',
        paragraphs: [
          'Las cuentas de invitado que no compraron se eliminan a los 30 días sin actividad.',
          'Los pedidos, pagos y comprobantes se conservan mientras lo exijan las obligaciones fiscales y contables.',
        ],
      },
      {
        heading: 'Lo que puede pedir',
        paragraphs: [
          'Con una cuenta puede descargar sus datos y eliminarla desde «Mi cuenta». Para corregir datos o hacer otra solicitud, escríbanos.',
        ],
      },
      {
        heading: 'Su navegador',
        paragraphs: [
          'Guardamos solo lo necesario para mantener su sesión y su carrito. No usamos herramientas de analítica ni de publicidad.',
        ],
      },
    ],
  },
  cancellation: {
    title: 'Cancelaciones y reembolsos',
    sections: [
      {
        heading: 'Antes de pagar',
        paragraphs: ['Puede cancelar su pedido sin ningún costo.'],
      },
      {
        heading: 'Después de pagar',
        paragraphs: [
          'Si avisa al menos 72 horas antes de la fecha de entrega, le devolvemos todo lo que pagó.',
          'Con menos tiempo el producto ya puede estar en preparación: revisamos cada caso.',
          'Además, la ley le permite retractarse dentro de los cinco días hábiles en los casos que señala el artículo 51 del Decreto 06-2003, siempre que no haya usado el producto.',
        ],
      },
      {
        heading: 'Si algo llega mal',
        paragraphs: [
          'Avísenos cuanto antes, con una foto. Por tratarse de alimentos, tiene hasta 7 días desde que lo recibió para reclamar; según el caso repondremos el producto o devolveremos su dinero.',
        ],
      },
      {
        heading: 'Cómo se devuelve',
        paragraphs: [
          'El reembolso se hace por el mismo medio con el que pagó o, si no es posible, por depósito a la cuenta que nos indique.',
        ],
      },
    ],
  },
  complaints: {
    title: 'Quejas y reclamos',
    sections: [
      {
        heading: 'Cómo presentar una queja',
        paragraphs: [
          `Escríbanos ${CONTACT}. Incluya el número de su pedido y cuéntenos qué pasó.`,
          'Respondemos en un máximo de 5 días hábiles.',
        ],
      },
      {
        heading: 'Si no queda conforme',
        paragraphs: ['Puede acudir a la Dirección de Atención y Asistencia al Consumidor (DIACO).'],
      },
    ],
  },
} as const satisfies Record<string, LegalDocument>;

export type LegalSlug = keyof typeof LEGAL_DOCUMENTS;

export function isLegalSlug(value: string | undefined): value is LegalSlug {
  return value !== undefined && Object.hasOwn(LEGAL_DOCUMENTS, value);
}
