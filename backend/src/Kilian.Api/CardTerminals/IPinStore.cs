namespace Kilian.Api.CardTerminals;

/// <summary>
/// Where the menu PINs of the card terminals live (research R3). A PIN is written as <c>pending</c> first and activated once SumUp confirmed
/// that the device has it, so a failed change never loses the PIN the device still has. The returned versions identify exactly one PIN.
/// </summary>
public interface IPinStore
{
    /// <summary>Stores <paramref name="pin"/> as a new pending version of the terminal's secret and returns the version id.</summary>
    Task<string> WritePendingAsync(Guid terminalId, string pin, CancellationToken cancellationToken = default);

    /// <summary>Marks <paramref name="version"/> as the active PIN of the terminal.</summary>
    Task ActivateAsync(Guid terminalId, string version, CancellationToken cancellationToken = default);

    /// <summary>The PIN of exactly <paramref name="version"/>, or <c>null</c> when there is none.</summary>
    Task<string?> ReadAsync(Guid terminalId, string version, CancellationToken cancellationToken = default);

    /// <summary>Deletes the terminal's secret with all versions; a missing secret counts as done.</summary>
    Task DeleteAsync(Guid terminalId, CancellationToken cancellationToken = default);
}
