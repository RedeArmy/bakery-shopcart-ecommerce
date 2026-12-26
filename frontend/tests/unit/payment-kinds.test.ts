import { describe, expect, it } from 'vitest';
import { isPaymentKind, paymentKind } from '../../src/features/payments/model/payment-kinds';

describe('payment kinds', () => {
  it('gives each kind its notice, and the deposit a second one while it is reviewed', () => {
    expect(paymentKind('Card')?.noticeKey('Pending')).toBe('orders.awaitingCard');
    expect(paymentKind('Cash')?.noticeKey('UnderReview')).toBe('orders.awaitingCash');
    expect(paymentKind('Deposit')?.noticeKey('Pending')).toBe('orders.awaitingDeposit');
    expect(paymentKind('Deposit')?.noticeKey('UnderReview')).toBe('orders.verifyingDeposit');
  });

  it('treats a payment with no kind as a deposit', () => {
    expect(paymentKind(undefined)).toBe(paymentKind('Deposit'));
  });

  it('lends no screen to a kind it does not know', () => {
    expect(paymentKind('Voucher')).toBeUndefined();
    expect(isPaymentKind('toString')).toBe(false);
  });
});
