using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class FrameOriginsTests
{
    [Theory]
    [InlineData("Serilog.Core.Logger", null, null, FrameOrigin.Logging)]
    [InlineData("System.Threading.Tasks.Task", null, null, FrameOrigin.Runtime)]
    [InlineData("java.lang.reflect.Method", null, null, FrameOrigin.Runtime)]
    [InlineData("android.os.Looper", null, null, FrameOrigin.Runtime)]
    [InlineData(null, "node:internal/process/task_queues", null, FrameOrigin.Runtime)]
    [InlineData(null, null, "void Task.ThrowIfExceptional(bool includeTaskCanceledExceptions)", FrameOrigin.Runtime)]
    [InlineData(null, null, "void ConfiguredTaskAwaitable<TResult>.GetResult()", FrameOrigin.Runtime)]
    [InlineData("Microsoft.EntityFrameworkCore.DbContext", null, null, FrameOrigin.Library)]
    [InlineData("UnityEngine.GameObject", null, null, FrameOrigin.Library)]
    [InlineData("anything.at_all", "/usr/lib/python3.12/site-packages/anything/at_all.py", null, FrameOrigin.Library)]
    [InlineData(null, @"C:\app\node_modules\express\lib\router.js", null, FrameOrigin.Library)]
    [InlineData("Shop.Orders.PaymentService", null, null, FrameOrigin.ProbablyApplication)]
    [InlineData("com.example.game.MainActivity", null, null, FrameOrigin.ProbablyApplication)]
    [InlineData("SystemMonitor.Program", null, null, FrameOrigin.ProbablyApplication)]
    [InlineData("orders", null, null, FrameOrigin.Unknown)]
    [InlineData(null, null, "void Orders.Pay(Order order)", FrameOrigin.Unknown)]
    [InlineData(null, null, "void TaskBoard.Move(Card card)", FrameOrigin.Unknown)]
    [InlineData(null, null, null, FrameOrigin.Unknown)]
    public void Of_TellsWhereAFrameComesFrom(string? module, string? filename, string? function, FrameOrigin expected) =>
        FrameOrigins.Of(module, filename, function).Should().Be(expected);
}
