using AssetsManager.Services.Monitor;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Monitor;

public sealed class ClientLockfileTests
{
    [Theory]
    [InlineData("LeagueClient:123:44321:fixture:https\r\n")]
    [InlineData("LeagueClient:123:44321:fixture:https")]
    public void ReadsClientEndpoint(string content)
    {
        var connection = ClientLockfile.Parse(content);
        Assert.Equal("https://127.0.0.1:44321", connection.BaseUrl);
        Assert.Equal("fixture", connection.Password);
    }

    [Theory]
    [InlineData("")]
    [InlineData("LeagueClient:123:44321:fixture")]
    [InlineData("LeagueClient:123:44321:fixture:http")]
    [InlineData("LeagueClient:123:44321::https")]
    [InlineData("LeagueClient:123:0:fixture:https")]
    [InlineData("LeagueClient:123:65536:fixture:https")]
    [InlineData("LeagueClient:123:abc:fixture:https")]
    public void RejectsInvalidConnections(string content) => Assert.Null(ClientLockfile.Parse(content));
}
