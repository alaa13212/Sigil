using Sigil.Application.Models.Events;

namespace Sigil.Application.Tests.Models;

public class DeviceNameTests
{
    [Theory]
    [InlineData("Pixel 9", "Google", null, "Google Pixel 9")]
    [InlineData("samsung SM-S931", "Samsung", null, "samsung SM-S931")]
    [InlineData("iPhone17,1", null, "iPhone", "iPhone17,1")]
    [InlineData(null, null, "iPad", "iPad")]
    [InlineData(null, "Google", null, null)]
    public void From_NamesTheDevice(string? model, string? brand, string? family, string? expected)
    {
        var context = new Dictionary<string, string?> { ["model"] = model, ["brand"] = brand, ["family"] = family };

        DeviceName.From(key => context.GetValueOrDefault(key)).Should().Be(expected);
    }
}
