using Sigil.Application.Models.IssueTrackers;
using Sigil.Application.Services;
using Sigil.Domain.Enums;

namespace Sigil.Application.Tests.Services;

public class TicketLabelTests
{
    [Theory]
    [InlineData(TrackerType.Jira, "SHOP-7", "https://acme.atlassian.net/browse/SHOP-7", "SHOP-7")]
    [InlineData(TrackerType.GitHub, "42", "https://github.com/acme/shop/issues/42", "#42")]
    [InlineData(TrackerType.Linear, "0f3c", "https://linear.app/acme/issue/ENG-12/checkout-fails", "ENG-12")]
    [InlineData(TrackerType.Linear, "0f3c", "https://linear.app/acme/issue", "Linear issue")]
    [InlineData(TrackerType.Linear, "0f3c", "not a url", "Linear issue")]
    [InlineData(TrackerType.Asana, "1209876543210", "https://app.asana.com/0/1/1209876543210", "Asana task")]
    public void For_NamesTheTicketAsItsTrackerDoes(TrackerType tracker, string id, string url, string expected) =>
        TicketLabel.For(new ExternalIssueLinkResponse(1, 1, tracker, id, url, null, DateTime.UnixEpoch, null)).Should().Be(expected);
}
