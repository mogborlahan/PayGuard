namespace PayGuard.Shared.Enums;

public enum KYCStatus
{
    NotSubmitted = 0,
    Pending = 1,
    Verified = 2,
    Rejected = 3,
    Expired = 4
}

public enum NotificationType
{
    Email = 0,
    SMS = 1,
    Push = 2,
    InApp = 3
}

public enum UserRole
{
    Buyer = 0,
    Seller = 1,
    Admin = 2,
    SuperAdmin = 3,
    SupportAgent = 4,
    FraudAnalyst = 5,
    Viewer = 6,
    Auditor = 7
}

public enum WalletStatus
{
    Active = 0,
    Frozen = 1,
    Closed = 2
}

public enum WalletTransactionType
{
    Credit = 0,
    Debit = 1
}
