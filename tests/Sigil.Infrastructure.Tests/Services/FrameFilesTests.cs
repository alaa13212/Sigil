using Sigil.Domain.Enums;
using Sigil.Infrastructure.Services;

namespace Sigil.Infrastructure.Tests.Services;

public class FrameFilesTests
{
    [Theory]
    [InlineData("webpack://shop/./src/cart.ts?a1b2", null, Platform.JavaScript, "src/cart.ts")]
    [InlineData("app:///src/cart.js", null, Platform.Node, "src/cart.js")]
    [InlineData(@"C:\build\Shop\Cart.cs", "Shop.Cart", Platform.CSharp, "build/Shop/Cart.cs")]
    [InlineData("/home/ci/shop/cart.py", "shop.cart", Platform.Python, "home/ci/shop/cart.py")]
    [InlineData("Cart.java", "com.acme.shop.Cart", Platform.Java, "com/acme/shop/Cart.java")]
    [InlineData("Cart.java", null, Platform.Java, "Cart.java")]
    [InlineData(null, "com.acme.shop.Cart", Platform.Java, null)]
    public void PathOf_LeavesOutWhereItWasBuilt(string? filename, string? module, Platform platform, string? expected) =>
        FrameFiles.PathOf(filename, module, platform).Should().Be(expected);

    [Theory]
    [InlineData("build/Shop/Cart.cs", "src/Shop/Cart.cs")]
    [InlineData("com/acme/shop/Cart.java", "app/src/main/java/com/acme/shop/Cart.java")]
    [InlineData("Cart.java", "app/src/main/java/com/acme/shop/Cart.java")]
    [InlineData("home/ci/repo/setup.py", "setup.py")]
    [InlineData("web/index.js", null)]
    [InlineData("Shop/Other.cs", null)]
    public void FindIn_NeedsTheDirectoryToAgree(string path, string? expected) =>
        FrameFiles.FindIn(["docs/index.js", "src/Shop/Cart.cs", "app/src/main/java/com/acme/shop/Cart.java", "setup.py"], path).Should().Be(expected);
}
