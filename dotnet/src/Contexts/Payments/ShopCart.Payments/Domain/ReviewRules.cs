using ShopCart.SharedKernel;

namespace ShopCart.Payments.Domain;

/// <summary>Lo que puede resultar de revisar un depósito o de cobrar en efectivo, y por qué se niega (docs/api/openapi).</summary>
internal static class ReviewRules
{
    public const string Approved = "Approved";
    public const string Orphan = "Orphan";
    public const string AmountMismatch = "AmountMismatch";

    /// <summary>El motivo del reembolso de un cobro con otro importe; también lo lee <c>VW_Reconciliation_Amounts</c>.</summary>
    public const string MismatchRefundReason = "Card charge of a different amount than the order";
    public const string AlreadyApproved = "AlreadyApproved";
    public const string RejectedAmountMismatch = "RejectedAmountMismatch";
    public const string Rejected = "Rejected";
    public const string RejectedOrderCancelled = "RejectedOrderCancelled";
    public const string AlreadyRejected = "AlreadyRejected";

    public const string AmountMismatchReason = "The deposited amount does not match the order total";

    public static readonly DomainError ReviewerNotAllowed = new("BUSINESS_RULE_VIOLATION", "Only an active operator or administrator can review deposits.");
    public static readonly DomainError CollectorNotAllowed = new("BUSINESS_RULE_VIOLATION", "Only an active operator or administrator can confirm a cash payment.");
    public static readonly DomainError AlreadyWasRejected = new("BUSINESS_RULE_VIOLATION", "The deposit was already rejected.");
    public static readonly DomainError NoProofUnderReview = new("BUSINESS_RULE_VIOLATION", "The deposit has no proof under review.");
    public static readonly DomainError NotUnderReview = new("BUSINESS_RULE_VIOLATION", "Only a deposit under review can be rejected.");
    public static readonly DomainError CashNotPending = new("BUSINESS_RULE_VIOLATION", "The cash payment is no longer pending.");
    public static readonly DomainError OrderNotPending = new("BUSINESS_RULE_VIOLATION", "The order is not pending payment.");
    public static readonly DomainError ReservationNotActive = new("BUSINESS_RULE_VIOLATION", "The reservation of the order is no longer active.");
}
