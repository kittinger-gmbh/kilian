using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Kilian.Api.CardTerminals;

namespace Kilian.Api.UnitTests.CardTerminals;

/// <summary>
/// The menu PIN generator with its deny list and the previous PIN (T009, research R3). The generator is injected, so the tests replay
/// the bytes it draws: denied values first, then an acceptable one.
/// </summary>
public sealed class MenuPinTests
{
    [Fact]
    public void Generate_ReturnsFourDigits()
    {
        using var rng = RandomNumberGenerator.Create();

        var pin = MenuPin.Generate(null, rng);

        Assert.Matches(new Regex("^[0-9]{4}$"), pin);
    }

    [Theory]
    [InlineData("0000")]
    [InlineData("1234")]
    [InlineData("1111")]
    [InlineData("9999")]
    [InlineData("0123")]
    [InlineData("6789")]
    [InlineData("9876")]
    [InlineData("3210")]
    public void Generate_SkipsEveryDeniedValue(string denied)
    {
        using var rng = new ReplayRandom(ValueOf(denied), ValueOf("7310"));

        Assert.Equal("7310", MenuPin.Generate(null, rng));
    }

    [Fact]
    public void Generate_SkipsThePreviousPin()
    {
        using var rng = new ReplayRandom(ValueOf("5820"), ValueOf("7310"));

        Assert.Equal("7310", MenuPin.Generate("5820", rng));
    }

    [Fact]
    public void Generate_SkipsDeniedValuesAndThePreviousPinInOrder()
    {
        using var rng = new ReplayRandom(ValueOf("2222"), ValueOf("5820"), ValueOf("4321"), ValueOf("7310"));

        Assert.Equal("7310", MenuPin.Generate("5820", rng));
    }

    [Theory]
    [InlineData("1243")]
    [InlineData("0124")]
    [InlineData("9785")]
    public void Generate_AcceptsValuesJustOutsideTheDenyList(string allowed)
    {
        using var rng = new ReplayRandom(ValueOf(allowed));

        Assert.Equal(allowed, MenuPin.Generate(null, rng));
    }

    [Fact]
    public void Generate_KeepsLeadingZeros()
    {
        using var rng = new ReplayRandom(7u);

        Assert.Equal("0007", MenuPin.Generate(null, rng));
    }

    private static uint ValueOf(string pin) => uint.Parse(pin, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Hands out the given values as the first four bytes of each draw (little endian), in order.</summary>
    private sealed class ReplayRandom(params uint[] values) : RandomNumberGenerator
    {
        private readonly Queue<uint> _values = new(values);

        public override void GetBytes(byte[] data)
        {
            var value = _values.Count > 0 ? _values.Dequeue() : throw new InvalidOperationException("No more replayed values.");
            BitConverter.GetBytes(value).CopyTo(data, 0);
        }
    }
}
