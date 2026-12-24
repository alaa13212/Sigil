using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class ExceptionTypeNameTests
{
    [Theory]
    [InlineData("System.NullReferenceException", "NullReferenceException")]
    [InlineData("java.lang.IllegalStateException", "IllegalStateException")]
    [InlineData(@"App\Exceptions\PaymentFailed", "PaymentFailed")]
    [InlineData("Shop::PaymentFailed", "PaymentFailed")]
    [InlineData("Shop.ApiException<Shop.Models.Problem>", "ApiException<Shop.Models.Problem>")]
    public void Short_DropsTheNamespace(string type, string expected) =>
        ExceptionTypeName.Short(type).Should().Be(expected);

    [Theory]
    [InlineData("TypeError")]
    [InlineData("System.Exception")]
    [InlineData("requests.Error")]
    [InlineData("*errors.errorString")]
    [InlineData("Payment failed. Try again")]
    [InlineData("Shop.")]
    [InlineData("Error.404")]
    public void Short_KeepsWhatWouldLoseItsMeaning(string type) =>
        ExceptionTypeName.Short(type).Should().Be(type);
}
