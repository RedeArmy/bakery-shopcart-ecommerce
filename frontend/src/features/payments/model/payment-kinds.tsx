import type { ComponentType } from 'react';
import { useTranslation } from 'react-i18next';
import type { components } from '../../../shared/api/generated/schema';
import { formatDateTime } from '../../../shared/lib/date';
import { BankAccountsInfo, type BankAccountInfo } from '../components/bank-accounts-info';
import { CardPayment } from '../components/card-payment';
import { CashInstructions } from '../components/cash-instructions';
import { DepositInstructions } from '../components/deposit-instructions';
import { ProofForm } from '../components/proof-form';
import type { Payment } from '../hooks/use-payment';

export type PaymentKind = components['schemas']['MethodOffer']['kind'];

interface CheckoutProps {
  method: components['schemas']['MethodOffer'];
  accounts: readonly BankAccountInfo[];
}

interface PanelProps {
  idOrder: number;
  payment: Payment;
  orderNumber: string;
  branchName: string | null | undefined;
  branchAddress: string | null | undefined;
}

/** Lo que cambia en las pantallas según el tipo de pago (ADR-0044). */
interface PaymentKindView {
  /** Lo que se explica al elegirlo en el checkout. */
  CheckoutDetail: ComponentType<Readonly<CheckoutProps>>;
  /** Lo que el cliente hace o ve en la pantalla del pago, bajo su estado. */
  Panel: ComponentType<Readonly<PanelProps>>;
  /** El grupo de textos de sus estados; el del depósito es el general. */
  statusGroup: '' | 'cash.' | 'card.';
  /** El aviso de un pedido que todavía no está pagado. */
  noticeKey: (orderPaymentStatus: string | null | undefined) => string;
}

function DepositCheckout({ method, accounts }: Readonly<CheckoutProps>) {
  const { t } = useTranslation();
  return (
    <>
      <p className="text-sm text-stone-600">{t('checkout.payment.depositText')}</p>
      {method.deadlineAt ? (
        <p className="text-sm text-stone-600">
          {t('checkout.payment.deadline', { date: formatDateTime(method.deadlineAt) })}
        </p>
      ) : null}
      <BankAccountsInfo accounts={accounts} />
    </>
  );
}

function CardCheckout() {
  const { t } = useTranslation();
  return <p className="text-sm text-stone-600">{t('checkout.payment.cardText')}</p>;
}

function CashCheckout() {
  const { t } = useTranslation();
  return <p className="text-sm text-stone-600">{t('checkout.payment.cashText')}</p>;
}

function DepositPanel({ idOrder, payment, orderNumber }: Readonly<PanelProps>) {
  if (payment.statusName !== 'Pending') return null;
  return (
    <>
      <DepositInstructions payment={payment} orderNumber={orderNumber} running />
      <ProofForm idOrder={idOrder} amount={payment.amount} />
    </>
  );
}

function CashPanel({ payment, orderNumber, branchName, branchAddress }: Readonly<PanelProps>) {
  if (payment.statusName !== 'Pending') return null;
  return (
    <CashInstructions
      payment={payment}
      orderNumber={orderNumber}
      branchName={branchName}
      branchAddress={branchAddress}
    />
  );
}

/** La tarjeta se muestra en cualquier estado: también confirma la vuelta desde el proveedor. */
function CardPanel({ idOrder, payment }: Readonly<PanelProps>) {
  return <CardPayment idOrder={idOrder} payment={payment} />;
}

// El tipo exige una entrada por cada tipo que declare el contrato: uno nuevo no compila hasta tener la suya
const KINDS: Record<PaymentKind, PaymentKindView> = {
  Deposit: {
    CheckoutDetail: DepositCheckout,
    Panel: DepositPanel,
    statusGroup: '',
    noticeKey: (status) =>
      status === 'UnderReview' ? 'orders.verifyingDeposit' : 'orders.awaitingDeposit',
  },
  Cash: {
    CheckoutDetail: CashCheckout,
    Panel: CashPanel,
    statusGroup: 'cash.',
    noticeKey: () => 'orders.awaitingCash',
  },
  Card: {
    CheckoutDetail: CardCheckout,
    Panel: CardPanel,
    statusGroup: 'card.',
    noticeKey: () => 'orders.awaitingCard',
  },
};

export const isPaymentKind = (kind: string | undefined): kind is PaymentKind =>
  kind !== undefined && Object.hasOwn(KINDS, kind);

/**
 * La vista de un tipo de pago. Sin tipo (el pago no se pudo consultar) es el depósito, el caso corriente; uno que esta versión no
 * conoce no hereda las pantallas de otro.
 */
export const paymentKind = (kind: string | undefined): PaymentKindView | undefined => {
  if (kind === undefined) return KINDS.Deposit;
  return isPaymentKind(kind) ? KINDS[kind] : undefined;
};
