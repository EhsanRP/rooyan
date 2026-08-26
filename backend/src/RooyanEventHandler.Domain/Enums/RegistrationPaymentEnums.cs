namespace RooyanEventHandler.Domain.Enums;

/// <summary>Registration state machine states (spec §9.1). Ordered as the flow progresses.</summary>
public enum RegistrationStatus
{
    /// <summary>User opened the registration flow.</summary>
    Started = 0,

    /// <summary>Collecting main participant name / last name / phone.</summary>
    CollectMainPerson = 1,

    /// <summary>Collecting companion participants.</summary>
    CollectCompanions = 2,

    /// <summary>Total amount computed from event price x participant count.</summary>
    Calculated = 3,

    /// <summary>Summary shown, waiting for user confirmation.</summary>
    AwaitingConfirmation = 4,

    /// <summary>Optional discount-code step.</summary>
    DiscountOptional = 5,

    /// <summary>Invoice + reservation created (capacity reserved).</summary>
    InvoiceCreated = 6,

    /// <summary>Waiting for the receipt upload.</summary>
    AwaitingReceipt = 7,

    /// <summary>Receipt submitted; awaiting admin verification.</summary>
    ReceiptSubmitted = 8,

    /// <summary>Payment approved — final state.</summary>
    Confirmed = 9,

    /// <summary>Cancelled by user/admin/expiry — reservation released.</summary>
    Cancelled = 10,

    /// <summary>Payment rejected; user may restart (reservation released).</summary>
    Rejected = 11
}

/// <summary>Invoice lifecycle status (spec §8.2, §9).</summary>
public enum InvoiceStatus
{
    /// <summary>Active invoice holding a capacity reservation.</summary>
    Active = 0,

    /// <summary>Expiration warning already delivered once.</summary>
    WarningSent = 1,

    /// <summary>Expired; reservation released.</summary>
    Expired = 2,

    /// <summary>Cancelled by user or admin; reservation released.</summary>
    Cancelled = 3,

    /// <summary>Settled via approved payment.</summary>
    Paid = 4
}

/// <summary>Capacity-holding reservation status (spec §5.4).</summary>
public enum ReservationStatus
{
    /// <summary>Holds capacity until it expires or is settled.</summary>
    Active = 0,

    /// <summary>Freed because invoice expired/cancelled or payment rejected.</summary>
    Released = 1,

    /// <summary>Payment approved — participants become confirmed.</summary>
    Confirmed = 2,

    /// <summary>Lapsed without settlement (worker-driven transition from Active).</summary>
    Expired = 3
}

/// <summary>Manual payment verification states (spec §9.3).</summary>
public enum PaymentStatus
{
    /// <summary>Invoice issued; no receipt yet.</summary>
    AwaitingReceipt = 0,

    /// <summary>User uploaded receipt(s); awaiting admin review.</summary>
    ReceiptSubmitted = 1,

    /// <summary>Admin approved — atomically confirms reservation and registration.</summary>
    Approved = 2,

    /// <summary>Admin rejected with reason; registration restart allowed.</summary>
    Rejected = 3
}

/// <summary>Status of one receipt submission batch (a Telegram album counts as one submission).</summary>
public enum ReceiptSubmissionStatus
{
    /// <summary>Files received and attached to the payment.</summary>
    Received = 0,

    /// <summary>Reviewed (approved or superseded by a later submission decision).</summary>
    Processed = 1,

    /// <summary>Submission itself rejected (e.g. unreadable); reason stored.</summary>
    Rejected = 2
}
