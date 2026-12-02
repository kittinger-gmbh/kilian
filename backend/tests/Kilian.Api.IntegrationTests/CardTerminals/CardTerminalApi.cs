using System.Security.Cryptography;
using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.CardTerminals;

/// <summary>A card terminal seeded by a test: its id and the SumUp reader id the fake knows it by.</summary>
public sealed record SeededTerminal(Guid Id, string ReaderId);

/// <summary>
/// Shared helpers of the card payment tests (feature 013, T020): a factory with the E2E test-auth switch (the fake SumUp client is the
/// <see cref="ISumUpClient"/>), seeding terminals directly in the database (the PIN goes to the <see cref="IPinStore"/> of the factory and its
/// version to <c>PinVersion</c>; the fake reader is online), assigning a terminal to a register, and the fake and the clock of the factory.
/// Terminals are created here, not through the admin screens, so each story's tests stay independent.
/// </summary>
internal sealed class CardTerminalApi(KilianFactory factory)
{
    public KilianFactory Factory => factory;

    /// <summary>The fake SumUp client of the factory: reader state, checkouts and the calls received.</summary>
    public FakeSumUpClient Fake => factory.Services.GetRequiredService<FakeSumUpClient>();

    /// <summary>The factory of the card payment tests: test auth on, the in-process label connector off.</summary>
    public static KilianFactory NewFactory() => new("E2E", new Dictionary<string, string?>
    {
        ["Testing:EnableTestAuth"] = "true",
        ["Testing:FakeLabelConnector"] = "false",
        // The tests run one step of the sweeper themselves (CardPaymentSweeper.RunOnceAsync); the loop must not race them.
        ["CardPayments:SweepIntervalSeconds"] = "0",
    });

    public static string UniqueName(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    /// <summary>
    /// Inserts an active terminal. With <paramref name="lockActive"/> its menu PIN is generated, written to the PIN store as a new version,
    /// activated and the version stored in <c>PinVersion</c>; without it the lock is off and there is no PIN. The fake reader is online.
    /// <paramref name="support"/> is the stored menu lock support (<see cref="MenuLockSupports"/>); it defaults to <c>supported</c>, so a seeded
    /// terminal with the lock off is the blocking case (<c>lockInactive</c>).
    /// </summary>
    public async Task<SeededTerminal> SeedTerminal(string name, bool lockActive = true, bool active = true, string? support = null)
    {
        var id = Guid.CreateVersion7();
        var readerId = "rdr_test_" + id.ToString("N")[..30];
        string? pinVersion = null;
        if (lockActive)
        {
            using var rng = RandomNumberGenerator.Create();
            var pin = MenuPin.Generate(null, rng);
            var store = factory.Services.GetRequiredService<IPinStore>();
            pinVersion = await store.WritePendingAsync(id, pin);
            await store.ActivateAsync(id, pinVersion);
        }

        Fake.AddReader(readerId, name);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        db.CardTerminals.Add(new CardTerminal
        {
            Id = id,
            Name = name,
            ReaderId = readerId,
            DeviceIdentifier = "FAKE-" + id.ToString("N")[..8],
            DeviceModel = "virtual-solo",
            MenuLockActive = lockActive,
            MenuLockSupport = support ?? MenuLockSupports.Supported,
            PinVersion = pinVersion,
            IsActive = active,
        });
        await db.SaveChangesAsync();
        return new SeededTerminal(id, readerId);
    }

    /// <summary>Assigns the terminal to the register (the register's <c>CardTerminalId</c>).</summary>
    public async Task Assign(Guid registerId, Guid terminalId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var register = await db.Set<Register>().FirstAsync(r => r.Id == registerId);
        register.CardTerminalId = terminalId;
        await db.SaveChangesAsync();
    }

    /// <summary>Moves the factory's clock (the fake's whole-euro checkouts succeed after two seconds of it).</summary>
    public void Advance(TimeSpan by) => factory.Time.Advance(by);
}
