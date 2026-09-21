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
    Auditor = 7,

    /// <summary>
    /// Least-privilege partial approver: sees the maker-checker queue and may approve Sensitive
    /// (Tier 2) configuration changes. Critical (Tier 3) changes stay SuperAdmin-only, the
    /// money-moving transaction approvals stay behind MakerChecker.Approve, and this role cannot
    /// propose config changes at all (no SystemConfig.Edit) — a checker is not also a maker.
    /// </summary>
    ConfigApprover = 8
}

public enum UserType
{
    App = 0,
    Backend = 1
}
