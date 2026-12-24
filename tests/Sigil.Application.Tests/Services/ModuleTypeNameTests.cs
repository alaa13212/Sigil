using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class ModuleTypeNameTests
{
    [Theory]
    [InlineData("Shop.Orders.PaymentService", "Pay", "PaymentService", "Shop.Orders", "Pay")]
    [InlineData("Shop.Orders+<PayAsync>d__7", "MoveNext", "Orders", "Shop", "PayAsync")]
    [InlineData("Shop.Orders+<>c__DisplayClass3_0", "<Pay>b__0", "Orders", "Shop", "<Pay>b__0")]
    [InlineData("Shop.Repository`1", "Load", "Repository", "Shop", "Load")]
    [InlineData("Program", "Main", "Program", null, "Main")]
    [InlineData("com.example.Orders", null, "Orders", "com.example", null)]
    public void Of_SeparatesTypeAndNamespace(string module, string? function, string type, string? ns, string? method) =>
        ModuleTypeName.Of(module, function).Should().Be(new ModuleTypeName(type, ns, method));
}
