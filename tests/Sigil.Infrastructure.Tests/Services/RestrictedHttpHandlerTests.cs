using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Tests.Services;

public class RestrictedHttpHandlerTests
{
    [Theory]
    [InlineData("http://127.0.0.1:1/")]
    [InlineData("http://localhost:1/")]
    [InlineData("http://169.254.169.254/")]
    public async Task BlockedAddress_IsRefusedWhenConnecting(string url)
    {
        using var client = new HttpClient(RestrictedHttpHandler.Create());

        var act = () => client.GetAsync(url);

        (await act.Should().ThrowAsync<HttpRequestException>()).WithMessage("*allowed address*");
    }
}
