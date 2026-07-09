using FsCheck;
using FsCheck.Xunit;
using PayGuard.Shared.Enums;
using PayGuard.Wallet.Domain;
using WalletEntity = PayGuard.Wallet.Domain.Wallet;

namespace PayGuard.Wallet.Tests;

/// <summary>
/// Property-based tests for the Wallet domain entity.
/// Verifies invariants over random sequences of Credit/Debit/Freeze/Unfreeze/Close
/// operations to catch edge cases that unit tests might miss.
/// </summary>
public class WalletPropertyTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private const string Currency = "NGN";

    /// <summary>
    /// Property: Balance must always be non-negative after any sequence of Credit/Debit operations.
    /// Debit operations that would make the balance negative must throw.
    /// </summary>
    [Property]
    public void Balance_NeverNegative_AfterAnySequence(NonNegativeInt[] credits, NonNegativeInt[] debits)
    {
        var wallet = new WalletEntity(UserId, Currency);

        foreach (var credit in credits)
        {
            if (credit.Get > 0)
                wallet.Credit(credit.Get, $"CR-{Guid.NewGuid():N}"[..20]);
        }

        foreach (var debit in debits)
        {
            try
            {
                if (debit.Get > 0)
                    wallet.Debit(debit.Get, $"DR-{Guid.NewGuid():N}"[..20]);
            }
            catch (InvalidOperationException)
            {
                // Expected when balance < amount
            }
        }

        Assert.True(wallet.Balance >= 0, $"Balance {wallet.Balance} is negative after sequence");
    }

    /// <summary>
    /// Property: Credit always increases the balance by exactly the credited amount.
    /// </summary>
    [Property]
    public void Credit_IncreasesBalance_ByExactAmount(PositiveInt amount)
    {
        var wallet = new WalletEntity(UserId, Currency);
        var initialBalance = wallet.Balance;
        var creditAmount = amount.Get;

        wallet.Credit(creditAmount, $"CR-{Guid.NewGuid():N}"[..20]);

        Assert.Equal(initialBalance + creditAmount, wallet.Balance);
    }

    /// <summary>
    /// Property: Debit throws InsufficientFunds when balance is too low,
    /// otherwise decreases balance by exactly the debited amount.
    /// </summary>
    [Property]
    public void Debit_CorrectlyUpdatesBalance_OrThrows(PositiveInt initialCredit, PositiveInt debitAmount)
    {
        var wallet = new WalletEntity(UserId, Currency);
        wallet.Credit(initialCredit.Get, "INIT");

        var initialBalance = wallet.Balance;
        var amount = debitAmount.Get;

        if (amount <= initialBalance)
        {
            wallet.Debit(amount, $"DR-{Guid.NewGuid():N}"[..20]);
            Assert.Equal(initialBalance - amount, wallet.Balance);
        }
        else
        {
            var ex = Record.Exception(() =>
                wallet.Debit(amount, $"DR-{Guid.NewGuid():N}"[..20]));
            Assert.NotNull(ex);
            Assert.IsType<InvalidOperationException>(ex);
            Assert.Contains("Insufficient", ex.Message);
            Assert.Equal(initialBalance, wallet.Balance);
        }
    }

    /// <summary>
    /// Property: Transaction count increases with each Credit/Debit operation.
    /// </summary>
    [Property]
    public void TransactionCount_Increases_WithEachOperation(NonNegativeInt[] amounts, bool isCredit)
    {
        var wallet = new WalletEntity(UserId, Currency);
        var expectedCount = 0;

        foreach (var amt in amounts)
        {
            if (amt.Get <= 0) continue;

            if (isCredit)
            {
                wallet.Credit(amt.Get, $"CR-{Guid.NewGuid():N}"[..20]);
                expectedCount++;
            }
            else
            {
                try
                {
                    wallet.Debit(amt.Get, $"DR-{Guid.NewGuid():N}"[..20]);
                    expectedCount++;
                }
                catch (InvalidOperationException)
                {
                    // Insufficient funds - transaction not created
                }
            }
        }

        Assert.Equal(expectedCount, wallet.Transactions.Count);
    }

    /// <summary>
    /// Property: Sequential Credit and Debit operations maintain the balance invariant
    /// that Balance = sum(Credits) - sum(Debits) for all successful operations.
    /// </summary>
    [Property]
    public void Balance_Equals_CreditsMinusDebits(NonNegativeInt[] amounts, bool[] isCredit)
    {
        var wallet = new WalletEntity(UserId, Currency);
        decimal totalCredits = 0;
        decimal totalDebits = 0;

        for (int i = 0; i < Math.Min(amounts.Length, isCredit.Length); i++)
        {
            if (amounts[i].Get <= 0) continue;

            if (isCredit[i])
            {
                wallet.Credit(amounts[i].Get, $"CR-{Guid.NewGuid():N}"[..20]);
                totalCredits += amounts[i].Get;
            }
            else
            {
                try
                {
                    wallet.Debit(amounts[i].Get, $"DR-{Guid.NewGuid():N}"[..20]);
                    totalDebits += amounts[i].Get;
                }
                catch (InvalidOperationException)
                {
                    // Expected — skip failed debits
                }
            }
        }

        Assert.Equal(totalCredits - totalDebits, wallet.Balance);
    }

    /// <summary>
    /// Property: A newly created wallet is always Active with zero balance.
    /// </summary>
    [Fact]
    public void NewWallet_AlwaysActive_WithZeroBalance()
    {
        var wallet = new WalletEntity(UserId, Currency);
        Assert.Equal(WalletStatus.Active, wallet.Status);
        Assert.Equal(0m, wallet.Balance);
        Assert.Equal(Currency, wallet.Currency);
        Assert.Equal(UserId, wallet.UserId);
    }

    /// <summary>
    /// Property: Freeze sets status to Frozen, Unfreeze restores Active.
    /// </summary>
    [Fact]
    public void FreezeUnfreeze_ChangesStatus_Correctly()
    {
        var wallet = new WalletEntity(UserId, Currency);

        wallet.Freeze();
        Assert.Equal(WalletStatus.Frozen, wallet.Status);
        Assert.NotNull(wallet.FrozenAt);

        wallet.Unfreeze();
        Assert.Equal(WalletStatus.Active, wallet.Status);
    }

    /// <summary>
    /// Property: Close throws when balance is positive, succeeds when balance is zero.
    /// </summary>
    [Property]
    public void Close_OnlyAllowed_WhenBalanceIsZero(NonNegativeInt initialCredit)
    {
        var wallet = new WalletEntity(UserId, Currency);

        if (initialCredit.Get > 0)
        {
            wallet.Credit(initialCredit.Get, "INIT");
            var ex = Record.Exception(() => wallet.Close());
            Assert.NotNull(ex);
            Assert.IsType<InvalidOperationException>(ex);
            Assert.Equal(WalletStatus.Active, wallet.Status);
        }
        else
        {
            wallet.Close();
            Assert.Equal(WalletStatus.Closed, wallet.Status);
        }
    }

    /// <summary>
    /// Property: Each transaction records the correct type based on the operation.
    /// </summary>
    [Property]
    public void Transaction_RecordsCorrectType(PositiveInt amount)
    {
        var wallet = new WalletEntity(UserId, Currency);
        wallet.Credit(amount.Get, "CR-REF");

        Assert.Single(wallet.Transactions);
        Assert.Equal(WalletTransactionType.Credit, wallet.Transactions.First().Type);

        wallet.Debit(amount.Get, "DR-REF");

        Assert.Equal(2, wallet.Transactions.Count);
        Assert.Equal(WalletTransactionType.Debit, wallet.Transactions.Last().Type);
    }

    /// <summary>
    /// Property: BalanceBefore and BalanceAfter are consistent on each transaction.
    /// </summary>
    [Property]
    public void Transactions_BalanceBeforeAndAfter_AreConsistent(NonNegativeInt[] amounts)
    {
        var wallet = new WalletEntity(UserId, Currency);
        decimal runningBalance = 0;

        foreach (var amt in amounts)
        {
            if (amt.Get <= 0) continue;

            // Credit
            wallet.Credit(amt.Get, $"CR-{Guid.NewGuid():N}"[..20]);
            runningBalance += amt.Get;

            var lastTx = wallet.Transactions.Last();
            Assert.Equal(runningBalance - amt.Get, lastTx.BalanceBefore);
            Assert.Equal(runningBalance, lastTx.BalanceAfter);
        }
    }
}
