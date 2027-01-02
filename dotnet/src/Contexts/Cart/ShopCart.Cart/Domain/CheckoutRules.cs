using ShopCart.SharedKernel;

namespace ShopCart.Cart.Domain;

/// <summary>Por qué un carrito no puede apartar sus unidades, con los códigos y mensajes que daban Express y el procedimiento.</summary>
public static class CheckoutRules
{
    private const string BusinessRule = "BUSINESS_RULE_VIOLATION";

    public static readonly DomainError NothingToBuy = new("CART_EMPTY", "The cart has no items");

    public static readonly DomainError UnavailableLines = new("CART_HAS_UNAVAILABLE_LINES", "A line of the cart can no longer be bought");

    public static readonly DomainError WindowNotConfigured = new(BusinessRule, "The reservation window is not configured.");

    public static readonly DomainError GuestNeedsAccount = new("ACCOUNT_REQUIRED", "Made-to-order products and personalisation need an account.");

    public static readonly DomainError SoldOut = new("CONFLICT", "One or more units are no longer available.");

    // Fase 1: no hay pasarela, así que la tarjeta nunca se ofrece; la fase de pagos lo cambia
    public static readonly DomainError MethodNotOffered = new("PAYMENT_METHOD_UNAVAILABLE", "The payment method is not offered for this order");

    public static readonly DomainError DeliveryNeedsAddress = new("VALIDATION_ERROR", "A delivery needs an address and no branch");

    public static readonly DomainError PickupNeedsBranch = new("VALIDATION_ERROR", "A pickup needs a branch and no address");

    public static readonly DomainError NotesOnlyForDelivery = new("VALIDATION_ERROR", "Delivery notes apply to a delivery only");

    public static readonly DomainError ReservationNotFound = new("NOT_FOUND", "Reservation not found.");

    public static readonly DomainError GuestContactRequired = new("GUEST_CONTACT_REQUIRED", "A guest must give a contact email before ordering.");

    public static readonly DomainError ReservationTaken = new("CONFLICT", "The reservation already belongs to another order.");

    public static readonly DomainError ReservationExpired = new("RESERVATION_EXPIRED", "The reservation is no longer valid.");

    public static readonly DomainError CartChanged = new("RESERVATION_EXPIRED", "The cart changed after the reservation.");

    public static readonly DomainError UnitsGone = new("INSUFFICIENT_STOCK", "One or more units are no longer available.");

    public static readonly DomainError BranchNotFound = new("NOT_FOUND", "Branch not found.");

    public static readonly DomainError AddressNotFound = new("NOT_FOUND", "Address not found.");

    public static readonly DomainError DateTooSoon = new("DELIVERY_DATE_TOO_SOON", "The requested delivery date is earlier than the lead time of the products allows.");

    public static readonly DomainError DateTooFar = new("DELIVERY_DATE_TOO_FAR", "The requested delivery date is further ahead than orders are taken.");

    public static readonly DomainError DateClosed = new("DELIVERY_DATE_CLOSED", "The bakery is closed on the requested date.");

    public static readonly DomainError DateFull = new("DELIVERY_DATE_FULL", "No more orders are taken for the requested date.");

    public static readonly DomainError CalendarBusy = new("CONFLICT", "The order book is being updated by another request; retry.");

    public static readonly DomainError TooManyCashOrders = new("CASH_ORDERS_LIMIT", "There are too many cash orders waiting to be paid.");

    public static readonly DomainError TooManyCashUnits = new("CASH_UNITS_LIMIT", "The unpaid cash orders would hold more units than allowed.");

    public static readonly DomainError CashDateTooFar = new("CASH_DATE_TOO_FAR", "The delivery date is too far ahead to pay in cash.");

    public static readonly DomainError BankAccountNotFound = new("NOT_FOUND", "Bank account not found.");

    public static readonly DomainError DepositWithoutAccount = new("DEPOSIT_UNAVAILABLE_NO_ACCOUNT", "There is no bank account to deposit into.");

    public static readonly DomainError DepositTooLate = new("DEPOSIT_UNAVAILABLE_FOR_DATE", "Too little time remains before the delivery date to pay by deposit.");

    public static readonly DomainError CouponBusy = new("CONFLICT", "The coupon is being used by another request; retry.");

    public static readonly DomainError NothingToPay = new(BusinessRule, "The order total must be greater than zero.");

    public static readonly DomainError LinesMismatch = new(BusinessRule, "The order lines do not add up to the order total.");

    public static readonly DomainError KeyInUse = new("IDEMPOTENCY_KEY_IN_USE", "The key was already used for another order.");
}
