using System.Diagnostics;
using Mbb.Core.Adb;

namespace Mbb.Core.Tests.Adb;

public class AddressInputTests
{
    [Theory]
    [InlineData("10.5.201.186:37573")]
    [InlineData("10 5 201 186 37573")]
    [InlineData(" 10.5.201.186 37573 ")]
    [InlineData("10,5,201,186:37573")]
    public void Address_AcceptsWhatPeopleType(string typed) =>
        Assert.Equal("10.5.201.186:37573", AddressInput.Address(typed));

    [Theory]
    [InlineData("")]
    [InlineData("10.5.201.186")]          // no port
    [InlineData("10.5.201.300:37573")]    // not an IP
    [InlineData("10.5.201.186:70000")]    // not a port
    [InlineData("10.5.201.186:37573 1")]  // something extra
    public void Address_RejectsTheRest(string typed) => Assert.Null(AddressInput.Address(typed));

    [Fact]
    public void Pairing_ReadsAddressAndCodeFromOneLine() =>
        Assert.Equal(("10.5.201.186:35777", "318798"), AddressInput.Pairing("10 5 201 186 35777 318798"));

    [Fact]
    public void Pairing_ReadsTheTwoFieldsJoined() =>
        Assert.Equal(("10.5.201.186:35777", "318798"), AddressInput.Pairing("10.5.201.186:35777", "318 798"));

    [Theory]
    [InlineData("10.5.201.186:35777", "31879")]   // code too short
    [InlineData("10.5.201.186:35777", "")]
    [InlineData("10.5.201.186", "318798")]        // no port
    public void Pairing_RejectsIncompleteInput(string address, string code) =>
        Assert.Null(AddressInput.Pairing(address, code));

    [Theory]
    [InlineData("adb connect 10.35.20.62:36227: failed to connect to 10.35.20.62:36227", true)]
    [InlineData("adb connect 10.35.20.62:5555: cannot connect to 10.35.20.62:5555: refused (10061)", false)]
    public void LooksUnpaired_TellsARejectedKeyFromAClosedPort(string message, bool unpaired) =>
        Assert.Equal(unpaired, AdbClient.LooksUnpaired(message));

    private sealed class OneAnswer(string output) : IProcessRunner
    {
        public List<string> Calls { get; } = [];
        public Task<(int Exit, string Out)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct = default)
        {
            Calls.Add(string.Join(' ', args));
            return Task.FromResult((0, output));
        }
        public Process Start(string exe, IReadOnlyList<string> args) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Pair_Succeeds_WhenAdbSaysSo()
    {
        var runner = new OneAnswer("Successfully paired to 10.5.201.186:35777 [guid=adb-R5CW31CFCHB-XSdooC]");
        await new AdbClient("adb", runner).PairAsync("10.5.201.186:35777", "318798");
        Assert.Equal(["pair 10.5.201.186:35777 318798"], runner.Calls);
    }

    [Fact]
    public async Task Pair_Throws_OnAWrongCode()
    {
        // adb exits 0 here too, so the output is what tells.
        var runner = new OneAnswer("Failed: Wrong password or connection was dropped.");
        var ex = await Assert.ThrowsAsync<AdbException>(() =>
            new AdbClient("adb", runner).PairAsync("10.5.201.186:35777", "000000"));
        Assert.Contains("Wrong password", ex.Message);
    }
}
