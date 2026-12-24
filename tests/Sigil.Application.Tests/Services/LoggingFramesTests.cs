using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class LoggingFramesTests
{
    [Theory]
    [InlineData("Microsoft.Extensions.Logging.Logger, Microsoft.Extensions.Logging, Version=10.0.0.0", null)]
    [InlineData("Microsoft.EntityFrameworkCore.Diagnostics.RelationalLoggerExtensions", null)]
    [InlineData("Serilog.Core.Logger", null)]
    [InlineData("Sentry", null)]
    [InlineData("org.slf4j.impl.Log4jLoggerAdapter", null)]
    [InlineData("logging", "logging/__init__.py")]
    [InlineData("logging.handlers", null)]
    [InlineData(@"Monolog\Logger", null)]
    [InlineData("log/slog", null)]
    [InlineData(null, "/app/node_modules/winston/lib/winston/logger.js")]
    [InlineData(null, @"C:\app\node_modules\@sentry\core\index.js")]
    public void IsLogging_KnowsTheLibraries(string? module, string? filename) =>
        LoggingFrames.IsLogging(module, filename).Should().BeTrue();

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("SerilogDemo.Orders", null)]
    [InlineData("logging_service.views", null)]
    [InlineData("login", "login.go")]
    [InlineData("Microsoft.AspNetCore.Server.Kestrel", null)]
    [InlineData(null, "/app/src/winston/setup.js")]
    public void IsLogging_LeavesOthersAlone(string? module, string? filename) =>
        LoggingFrames.IsLogging(module, filename).Should().BeFalse();

    [Theory]
    [InlineData("void Logger.Log<TState>(LogLevel logLevel, EventId eventId, TState state)+LoggerLog(LogLevel logLevel)")]
    [InlineData("void LoggerExtensions.LogWarning(ILogger logger, string message, params object[] args)")]
    [InlineData("void <>c__DisplayClass20_0<T1, T2>.<Define>g__Log|0(?)+Log(ILogger logger, T1 arg1)")]
    [InlineData("void EventDefinition<TParam1, TParam2>.Log<TLoggerCategory>(IDiagnosticsLogger<TLoggerCategory> logger)")]
    [InlineData("Task RelationalCommandDiagnosticsLogger.CommandErrorAsync(IRelationalConnection connection)")]
    public void IsLogging_KnowsDotNetSignaturesWithoutModule(string function)
    {
        LoggingFrames.IsLogging(null, null, function).Should().BeTrue();
        LoggingFrames.DisplayCulprit(" in " + function).Should().BeNull();
    }

    [Theory]
    [InlineData("void Logger.Log(string message)")]
    [InlineData("async Task AuditLog.WriteAsync(string actor, ILogger logger)")]
    [InlineData("new ImageService(ILogger<ImageService> logger)")]
    [InlineData("async Task<RelationalDataReader> RelationalCommand.ExecuteReaderAsync(RelationalCommandParameterObject parameterObject)")]
    [InlineData("async Task Login.LoginAsync()")]
    public void IsLogging_LeavesOtherSignaturesAlone(string function) =>
        LoggingFrames.IsLogging(null, null, function).Should().BeFalse();

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("Microsoft.Extensions.Logging.Logger, Microsoft.Extensions.Logging in void Logger.Log<TState>(…)", null)]
    [InlineData(" in handleClick", "handleClick")]
    [InlineData(" in ", null)]
    [InlineData("Shop.Orders in Handle", "Shop.Orders in Handle")]
    [InlineData("Npgsql.Connector, Npgsql, Version=10.0.0.0, Culture=neutral, PublicKeyToken=5d8b90d52f46fda7 in Task Connector.Open(int a, bool b)", "Npgsql.Connector in Task Connector.Open(int a, bool b)")]
    [InlineData("something else", "something else")]
    public void DisplayCulprit_LeavesOutTheLibrary(string? stored, string? shown) =>
        LoggingFrames.DisplayCulprit(stored).Should().Be(shown);
}
