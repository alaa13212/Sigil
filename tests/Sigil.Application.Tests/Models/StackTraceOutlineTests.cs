using Sigil.Application.Models.Events;

namespace Sigil.Application.Tests.Models;

public class StackTraceOutlineTests
{
    private static StackFrameResponse Frame(string? module, bool inApp = false, string function = "Run") =>
        new(function, null, null, null, module, inApp);

    private static IEnumerable<StackFrameResponse> Frames(string module, int count) =>
        Enumerable.Range(0, count).Select(_ => Frame(module));

    private static IEnumerable<(FrameGroupKind, int)> Shape(StackTraceOutline outline) =>
        outline.Groups.Select(g => (g.Kind, g.Frames.Count));

    [Fact]
    public void Of_MarkedFrames_FoldsTheFrameworkAroundThem()
    {
        var frames = new[] { Frame("System.Linq"), Frame("Shop.Orders", inApp: true), Frame("Microsoft.AspNetCore"), Frame("Microsoft.AspNetCore") };

        var outline = StackTraceOutline.Of(frames, foldFramework: true);

        Shape(outline).Should().Equal((FrameGroupKind.Framework, 1), (FrameGroupKind.Shown, 1), (FrameGroupKind.Framework, 2));
        outline.Probable.Should().BeEmpty();
        outline.Start.Should().BeNull();
        Shape(StackTraceOutline.Of(frames, foldFramework: false)).Should().Equal((FrameGroupKind.Shown, 4));
    }

    [Fact]
    public void Of_NoMarkedFrame_FoldsLoggingAndRuntime_AndStartsAtTheLikelyApplication()
    {
        var application = Frame("Shop.Orders.PaymentService");
        StackFrameResponse[] frames =
        [
            Frame("Microsoft.Extensions.Logging.Logger"), Frame("Serilog.Core.Logger"),
            Frame("Npgsql.NpgsqlConnection"),
            Frame("System.Threading.Tasks.Task"), Frame("System.Runtime.CompilerServices.TaskAwaiter"),
            application,
        ];

        var outline = StackTraceOutline.Of(frames, foldFramework: true);

        Shape(outline).Should().Equal(
            (FrameGroupKind.Logging, 2), (FrameGroupKind.Shown, 1), (FrameGroupKind.Runtime, 2), (FrameGroupKind.Shown, 1));
        outline.Start.Should().BeSameAs(application);
        outline.Probable.Should().ContainSingle();
    }

    [Fact]
    public void Of_SingleRuntimeFrame_StaysInPlace()
    {
        StackFrameResponse[] frames =
            [Frame("Npgsql.NpgsqlConnection"), Frame("System.Threading.Tasks.Task"), Frame("Npgsql.NpgsqlCommand"), Frame("Shop.Orders")];

        Shape(StackTraceOutline.Of(frames, foldFramework: true)).Should().Equal((FrameGroupKind.Shown, 4));
    }

    [Fact]
    public void Of_LongTrace_FoldsTheEnd()
    {
        StackFrameResponse[] frames = [.. Frames("Microsoft.AspNetCore.Routing", 30)];

        var outline = StackTraceOutline.Of(frames, foldFramework: true);

        Shape(outline).Should().Equal((FrameGroupKind.Shown, 10), (FrameGroupKind.Rest, 20));
        outline.Start.Should().BeSameAs(frames[0]);
    }

    [Fact]
    public void Of_LongTrace_ShowsTheLikelyApplicationHoweverDeepItIs()
    {
        StackFrameResponse[] frames = [.. Frames("Microsoft.AspNetCore.Routing", 14), Frame("Shop.Orders.Checkout"), .. Frames("Microsoft.AspNetCore.Hosting", 15)];

        var outline = StackTraceOutline.Of(frames, foldFramework: true);

        Shape(outline).Should().Equal((FrameGroupKind.Shown, 15), (FrameGroupKind.Rest, 15));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(12)]
    [InlineData(40)]
    public void Of_LosesNoFrameAndKeepsTheOrder(int count)
    {
        string[] modules = ["Serilog.Core.Logger", "System.Threading.Tasks.Task", "System.Runtime.X", "Npgsql.Y", "Shop.Orders", "orders"];
        var frames = Enumerable.Range(0, count).Select(i => Frame(modules[i * 7 % 6], function: $"F{i}")).ToList();

        StackTraceOutline.Of(frames, foldFramework: true).Groups.SelectMany(g => g.Frames).Should().Equal(frames);
    }

    [Fact]
    public void Of_ShortOrRuntimeOnlyTrace_FoldsNothing()
    {
        Shape(StackTraceOutline.Of([Frame("System.Threading.X"), Frame("System.Threading.Y"), Frame("Shop.Orders")], true))
            .Should().Equal((FrameGroupKind.Shown, 3));
        Shape(StackTraceOutline.Of([.. Frames("System.Threading.X", 6)], true)).Should().Equal((FrameGroupKind.Shown, 6));
        StackTraceOutline.Of([], true).Groups.SelectMany(g => g.Frames).Should().BeEmpty();
    }

    [Fact]
    public void Of_EqualFramesOfARecursion_AreToldApart()
    {
        StackFrameResponse[] frames = [.. Frames("Shop.Orders.Tree", 5)];

        StackTraceOutline.Of(frames, foldFramework: true).Probable.Should().HaveCount(5);
    }
}
