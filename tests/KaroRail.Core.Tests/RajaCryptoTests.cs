using KaroRail.Core.Crypto;
using KaroRail.Core.Models;

namespace KaroRail.Core.Tests;

public class RajaCryptoTests
{
    [Fact]
    public void BuildPlaintext_MatchesRajaFormat()
    {
        var query = new TrainSearchQuery(189, 1, "14050615", 2, TicketType.Family);

        var plaintext = RajaCrypto.BuildPlaintext(query);

        Assert.Equal("189-1-Family-1-14050615--2-false-0-0-L1", plaintext);
    }

    [Fact]
    public void EncryptQ_And_DecryptQ_RoundTripsPlaintext()
    {
        const string plaintext = "191-448-Car-1-14050609--1-false-0-0-L1";
        const string passphrase = "my-secret-xrs-passphrase";

        var blob = RajaCrypto.EncryptQ(plaintext, passphrase);
        var bytes = Convert.FromBase64String(blob);
        var decrypted = RajaCrypto.DecryptQ(blob, passphrase);

        Assert.True(bytes.Length >= 48);
        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public void DecryptQ_DecryptsStandardRajaBlob()
    {
        const string testBlob = "p+lLheGtDO9GRTDJVdo4S+aLtzLT6jgeVr6/uq+1nPu0lL7kjbpLBsFMy5tBlOwsRdRSy/1w6wOUymI8pJt/8pRP44qZSAnjHUGa8cYwJ9A=";

        var decrypted = RajaCrypto.DecryptQ(testBlob, "raja-test-passphrase");

        Assert.Equal("189-1-Family-1-14050615--1-false-0-0-L1", decrypted);
    }
}
