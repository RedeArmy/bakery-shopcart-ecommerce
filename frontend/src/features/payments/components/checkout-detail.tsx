import type { components } from '../../../shared/api/generated/schema';
import { paymentKind } from '../model/payment-kinds';
import type { BankAccountInfo } from './bank-accounts-info';

/** Lo que se explica en el checkout del método elegido, según su tipo de pago. */
export function CheckoutDetail({
  method,
  accounts,
}: Readonly<{
  method: components['schemas']['MethodOffer'];
  accounts: readonly BankAccountInfo[];
}>) {
  const Detail = paymentKind(method.kind)?.CheckoutDetail;
  return Detail === undefined ? null : <Detail method={method} accounts={accounts} />;
}
