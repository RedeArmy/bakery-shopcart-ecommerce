// cspell:disable
/**
 * Los bancos de Guatemala, como participan en la Cámara de Compensación Bancaria del Banco de Guatemala (sin el propio Banguat):
 * https://banguat.gob.gt/sites/default/files/banguat/Publica/SPagos/participantesCCB.pdf (archivo de octubre de 2025).
 * El nombre elegido es el que se guarda y el que lee el cliente.
 */
export const GUATEMALAN_BANKS = [
  'BAC (Banco de América Central)',
  'Banco Agromercantil (BAM)',
  'Banco Azteca',
  'Banco Credicorp',
  'Banco Cuscatlán',
  'Banco de Antigua',
  'Banco de Desarrollo Rural (Banrural)',
  'Banco de los Trabajadores (Bantrab)',
  'Banco Ficohsa',
  'Banco G&T Continental',
  'Banco Industrial',
  'Banco Internacional',
  'Banco INV',
  'Banco Multimoney',
  'Banco Nexa',
  'Banco Promerica',
  'Citibank',
  'Crédito Hipotecario Nacional (CHN)',
  'Vivibanco',
] as const;

export const isGuatemalanBank = (name: string): boolean =>
  (GUATEMALAN_BANKS as readonly string[]).includes(name);
