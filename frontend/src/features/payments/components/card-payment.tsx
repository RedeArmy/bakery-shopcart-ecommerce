import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../../../shared/api';
import { Button } from '../../../shared/ui/button';
import { Price } from '../../../shared/ui/price';
import { useCardCheckout, useVerifyCardPayment } from '../hooks/use-payment';
import type { Payment } from '../hooks/use-payment';

/** Estados en los que ya no hay nada que preguntar al proveedor. */
const CLOSED = new Set(['Approved', 'Refunded']);

/**
 * El pago con tarjeta: el botón que lleva a la página del proveedor y la comprobación al volver. La tienda no ve la tarjeta, y
 * volver no prueba que se pagó, así que se pregunta una vez al abrir la pantalla. Un pago vencido o cancelado también se
 * pregunta: si el dinero llegó tarde, hay que decirlo.
 */
export function CardPayment({ idOrder, payment }: Readonly<{ idOrder: number; payment: Payment }>) {
  const { t } = useTranslation();
  const checkout = useCardCheckout(idOrder);
  const verify = useVerifyCardPayment(idOrder);
  const asked = useRef(false);
  const closed = CLOSED.has(payment.statusName);

  useEffect(() => {
    if (closed || asked.current) return;
    asked.current = true;
    verify.mutate();
  }, [closed]);

  const outcome = verify.data?.outcome;
  const notApplied = outcome === 'Orphan' || outcome === 'AmountMismatch';

  if (notApplied) {
    return (
      <p role="alert" className="rounded-card bg-amber-50 p-4 text-sm text-amber-900">
        {t('payment.card.notApplied')}
      </p>
    );
  }
  if (payment.statusName !== 'Pending') return null;

  return (
    <section
      aria-labelledby="card-payment"
      className="space-y-3 rounded-card border border-stone-200 bg-white p-5"
    >
      <h2 id="card-payment" className="text-2xl text-stone-900">
        {t('payment.card.title')}
      </h2>
      <p className="text-sm text-stone-700">{t('payment.card.note')}</p>
      <p className="text-sm text-stone-700">
        {t('payment.card.amount')} <Price amount={payment.amount} />
      </p>
      <div className="flex flex-wrap gap-3">
        <Button
          loading={checkout.isPending || checkout.isSuccess}
          onClick={() => {
            checkout.mutate();
          }}
        >
          {t('payment.card.pay')}
        </Button>
        <Button
          variant="secondary"
          loading={verify.isPending}
          onClick={() => {
            verify.mutate();
          }}
        >
          {t('payment.card.check')}
        </Button>
      </div>
      {outcome === 'NotPaid' ? (
        <output className="block text-sm text-stone-600">{t('payment.card.notPaid')}</output>
      ) : null}
      {checkout.isError ? (
        <p role="alert" className="text-sm text-red-700">
          {errorMessage(checkout.error)}
        </p>
      ) : null}
    </section>
  );
}
