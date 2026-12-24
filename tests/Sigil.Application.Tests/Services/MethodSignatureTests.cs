using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class MethodSignatureTests
{
    [Theory]
    [InlineData("void Orders.Pay(Order order)", "Orders.Pay", "(Order order)", null)]
    [InlineData("async Task<bool> Orders.PayAsync(Order order, CancellationToken token)", "Orders.PayAsync", "(Order order, CancellationToken token)", null)]
    [InlineData("Task<Dictionary<string, int>> Repository<TItem, TKey>.LoadAsync<T>(Func<T, bool> filter)", "Repository<TItem, TKey>.LoadAsync<T>", "(Func<T, bool> filter)", null)]
    [InlineData("(int Count, string Name) Orders.Describe(int id)", "Orders.Describe", "(int id)", null)]
    [InlineData("new Order(string id)", "new Order", "(string id)", null)]
    [InlineData("async Task Orders.PayAsync(Order order)+(Line line) => { }", "Orders.PayAsync", "(Order order)", "lambda")]
    [InlineData("void Orders.Pay()+Validate(Line line)", "Orders.Pay", "()", "Validate")]
    [InlineData("IEnumerable<Line> Orders.Lines()+MoveNext()", "Orders.Lines", "()", null)]
    public void Parse_SplitsAReadableSignature(string function, string method, string parameters, string? nested) =>
        MethodSignature.Parse(function).Should().Be(new MethodSignature(method, parameters, nested));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("MoveNext")]
    [InlineData("<PayAsync>b__0")]
    [InlineData("handle(order)")]
    [InlineData("main.(*Server).Handle")]
    [InlineData("Object.pay (orders.js)")]
    [InlineData("shop::Orders::pay(int)")]
    [InlineData("void Orders.Pay(Order order")]
    public void Parse_AnythingElse_ReturnsNull(string? function) =>
        MethodSignature.Parse(function).Should().BeNull();

    [Fact]
    public void Shorten_KeepsTypeAndMethod()
    {
        MethodSignature.Shorten("void Orders.Pay(Order order)+Validate(Line line)").Should().Be("Orders.Pay › Validate");
        MethodSignature.Shorten("com.example.shop.Orders in pay").Should().Be("com.example.shop.Orders in pay");
    }
}
