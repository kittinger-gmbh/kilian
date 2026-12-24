using Kilian.Api.CardTerminals;
using Kilian.Api.Fiscal;
using Kilian.Api.History;
using Kilian.Api.Pos;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Stock;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Registers;

/// <summary>
/// The contract's <c>DayStatus</c> values (data-model "New: RegisterDays", contract <c>Register</c>): <c>none</c> (no transaction today and
/// no open earlier day), <c>open</c> (today's day is open), <c>closed</c> (today's day is closed), <c>closingMissing</c> (an earlier day is
/// still open and blocks every transaction).
/// </summary>
public static class RegisterDayStatus
{
    public const string None = "none";
    public const string Open = "open";
    public const string Closed = "closed";
    public const string ClosingMissing = "closingMissing";

    /// <param name="openDayDate">The date of the day currently open on the register, or <c>null</c>.</param>
    /// <param name="todayStatus">The status of today's day row, or <c>null</c> when there is none.</param>
    /// <param name="today">The current calendar date in the shop time zone.</param>
    public static string Of(DateOnly? openDayDate, DayStatus? todayStatus, DateOnly today)
    {
        if (openDayDate is { } date && date < today)
        {
            return ClosingMissing;
        }

        return todayStatus switch
        {
            DayStatus.Open => Open,
            DayStatus.Closed => Closed,
            _ => None,
        };
    }
}

/// <summary>The register's receipt printer with its effective status (feature 011), as <c>receiptPrinter</c> of a register.</summary>
public sealed record ReceiptPrinterRef(Guid Id, string Name, string Status)
{
    /// <summary>Reads the printer and its effective status; <c>null</c> when the register has none.</summary>
    public static async Task<ReceiptPrinterRef?> LoadAsync(Data.KilianDbContext db, Printers.PrinterPresence presence, Guid? printerId, CancellationToken cancellationToken)
    {
        if (printerId is not { } id)
        {
            return null;
        }

        var name = await db.Printers.AsNoTracking().Where(p => p.Id == id).Select(p => p.Name).FirstOrDefaultAsync(cancellationToken);
        var status = name is null ? null : await Printers.PrinterQueries.EffectiveStatusNameAsync(db, presence, id, cancellationToken);
        return name is null || status is null ? null : new ReceiptPrinterRef(id, name, status);
    }
}

/// <summary>
/// The <c>Register</c> schema of the API contract: master data plus the cash state. <see cref="Etag"/> is what <c>If-Match</c> expects;
/// the balance and the day status come from <see cref="Pos.RegisterState"/> and the day rows, so sales do not change the ETag (research R3).
/// </summary>
public sealed record RegisterResponse(
    Guid Id,
    string Name,
    LocationRef Location,
    ProceedsAccountRef Account,
    ReceiptPrinterRef? ReceiptPrinter,
    bool IsActive,
    decimal Balance,
    string DayStatus,
    DateOnly? OpenDayDate,
    DateTimeOffset? OpenedAt,
    string Etag,
    CardTerminalSummaryResponse? CardTerminal,
    RegisterFiscalSummary Fiscal)
{
    /// <summary>
    /// <paramref name="openDay"/> is the day <see cref="RegisterState.OpenDayId"/> points at (or <c>null</c>); <paramref name="today"/> is
    /// today's day row (or <c>null</c>). <paramref name="location"/> and <paramref name="account"/> are the references of the register;
    /// <paramref name="fiscal"/> is the fiscal summary of the tile (feature 012).
    /// </summary>
    public static RegisterResponse From(
        Register register,
        LocationRef location,
        ProceedsAccountRef account,
        RegisterState state,
        RegisterDay? openDay,
        RegisterDay? today,
        DateOnly todayDate,
        RegisterFiscalSummary fiscal,
        CardTerminalSummaryResponse? cardTerminal = null,
        ReceiptPrinterRef? receiptPrinter = null) =>
        new(
            register.Id,
            register.Name,
            location,
            account,
            receiptPrinter,
            register.IsActive,
            state.Balance,
            RegisterDayStatus.Of(openDay?.Date, today?.Status, todayDate),
            openDay?.Date,
            openDay?.OpenedAt,
            Hosting.ETags.Format(register.RowVersion),
            cardTerminal,
            fiscal);
}

/// <summary>
/// The <c>RegisterDetails</c> schema: a <see cref="RegisterResponse"/> plus created and last-changed stamps and whether any transaction
/// exists (the account is then locked and the register cannot be deleted). The stamps' <c>by</c> is only set for <c>registers.manage</c>.
/// </summary>
public sealed record RegisterDetails(
    Guid Id,
    string Name,
    LocationRef Location,
    ProceedsAccountRef Account,
    ReceiptPrinterRef? ReceiptPrinter,
    bool IsActive,
    decimal Balance,
    string DayStatus,
    DateOnly? OpenDayDate,
    DateTimeOffset? OpenedAt,
    string Etag,
    CardTerminalSummaryResponse? CardTerminal,
    RegisterFiscalSummary Fiscal,
    ChangeStamp Created,
    ChangeStamp LastChanged,
    bool HasTransactions)
{
    public static RegisterDetails From(RegisterResponse register, ChangeStamp created, ChangeStamp lastChanged, bool hasTransactions) =>
        new(
            register.Id,
            register.Name,
            register.Location,
            register.Account,
            register.ReceiptPrinter,
            register.IsActive,
            register.Balance,
            register.DayStatus,
            register.OpenDayDate,
            register.OpenedAt,
            register.Etag,
            register.CardTerminal,
            register.Fiscal,
            created,
            lastChanged,
            hasTransactions);
}
