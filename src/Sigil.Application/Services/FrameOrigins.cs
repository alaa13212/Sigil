using System.Text.RegularExpressions;

namespace Sigil.Application.Services;

/// <summary>Where the code of a stack frame comes from, as far as its names tell.</summary>
public enum FrameOrigin
{
    /// <summary>The names say too little, as a .NET signature without a namespace.</summary>
    Unknown,

    /// <summary>A logging library or an error SDK.</summary>
    Logging,

    /// <summary>What runs code without being part of its story: thread pools, async machinery, reflection, test runners.</summary>
    Runtime,

    /// <summary>A widely used library or framework.</summary>
    Library,

    /// <summary>A namespace that belongs to no known library, which makes it likely to be the application.</summary>
    ProbablyApplication,
}

/// <summary>Tells frames apart when the SDK marked none of them as the application's own.</summary>
public static partial class FrameOrigins
{
    /// <summary>Namespaces, packages and modules, each of which also covers what is below it.</summary>
    private static readonly string[] RuntimeModules =
    [
        // .NET and Unity
        "System.Threading", "System.Runtime", "System.Reflection", "System.RuntimeMethodHandle",
        "UnityEngine.UnitySynchronizationContext", "UnityEngine.SetupCoroutine", "Cysharp.Threading.Tasks",
        // Java, Kotlin and Android
        "java.lang.reflect", "java.lang.invoke", "java.lang.Thread", "java.util.concurrent", "jdk.internal", "sun.reflect",
        "com.sun.proxy", "jdk.proxy1", "jdk.proxy2", "jdk.proxy3", "kotlin.coroutines", "kotlinx.coroutines",
        "android.os.Handler", "android.os.Looper", "com.android.internal.os", "dalvik.system",
        "org.junit", "org.gradle", "worker.org.gradle", "org.testng", "androidx.test",
        // Python
        "threading", "asyncio", "concurrent.futures", "runpy", "importlib", "_pytest", "pluggy", "unittest",
        // Go
        "runtime", "testing",
    ];

    private static readonly string[] LibraryModules =
    [
        // .NET and Unity
        "System", "Microsoft", "Windows", "Mono", "UnityEngine", "UnityEditor", "Newtonsoft", "Npgsql", "MySqlConnector", "MySql",
        "Oracle", "MongoDB", "StackExchange", "Azure", "Amazon", "Google", "Hangfire", "Quartz", "Polly", "MediatR", "AutoMapper",
        "FluentValidation", "Dapper", "RabbitMQ", "MassTransit", "Grpc", "RestSharp", "Refit", "Swashbuckle", "Autofac", "Castle",
        "Cysharp", "DG.Tweening", "Zenject", "TMPro", "Xamarin", "Avalonia",
        // Java, Kotlin and Android
        "java", "javax", "jakarta", "jdk", "sun", "com.sun", "kotlin", "kotlinx", "scala", "groovy", "android", "androidx", "com.android",
        "com.google", "org.springframework", "org.apache", "org.hibernate", "org.jetbrains", "org.eclipse", "org.jboss", "org.codehaus",
        "org.mockito", "org.postgresql", "org.mongodb", "org.redisson", "com.fasterxml", "com.mysql", "com.zaxxer", "com.squareup",
        "com.microsoft", "com.amazonaws", "io.netty", "io.ktor", "io.reactivex", "io.micronaut", "io.quarkus", "io.grpc", "io.lettuce",
        "reactor", "okhttp3", "okio", "retrofit2", "redis.clients",
        // Python
        "django", "rest_framework", "flask", "werkzeug", "jinja2", "sqlalchemy", "requests", "urllib3", "http.client", "json.decoder", "celery",
        "kombu", "starlette", "uvicorn", "fastapi", "pydantic", "gunicorn", "aiohttp", "httpx", "numpy", "pandas", "psycopg2",
        // PHP
        "Illuminate", "Laravel", "Symfony", "Doctrine", "GuzzleHttp", "PHPUnit",
        // Go
        "net", "database/sql", "encoding", "github.com/gin-gonic", "google.golang.org", "golang.org", "gorm.io",
    ];

    /// <summary>Folders that hold installed code. A module can have any name, so the path decides first.</summary>
    private static readonly string[] LibraryPaths =
        ["/node_modules/", "/site-packages/", "/dist-packages/", "/lib/python", "/vendor/", "/usr/local/go/", "/go/pkg/mod/", "/gems/"];

    public static FrameOrigin Of(string? module, string? filename = null, string? function = null)
    {
        if (LoggingFrames.IsLogging(module, filename, function)) return FrameOrigin.Logging;

        var path = $"/{filename?.Replace('\\', '/')}";
        if (path.StartsWith("/node:internal/", StringComparison.Ordinal) || path.StartsWith("/<frozen ", StringComparison.Ordinal))
            return FrameOrigin.Runtime;

        if (string.IsNullOrEmpty(module))
        {
            if (MethodSignature.Parse(function) is { } signature && DotNetRuntimeMethod().IsMatch(signature.Method)) return FrameOrigin.Runtime;
            return IsInstalled(path) ? FrameOrigin.Library : FrameOrigin.Unknown;
        }

        if (RuntimeModules.Any(known => ModuleNames.Covers(known, module))) return FrameOrigin.Runtime;
        if (IsInstalled(path) || LibraryModules.Any(known => ModuleNames.Covers(known, module))) return FrameOrigin.Library;

        // A single word can be the standard library of any language
        return module.AsSpan().IndexOfAny('.', '\\', '/') > 0 ? FrameOrigin.ProbablyApplication : FrameOrigin.Unknown;
    }

    private static bool IsInstalled(string path) => LibraryPaths.Any(folder => path.Contains(folder, StringComparison.Ordinal));

    /// <summary>
    /// Types of the .NET runtime that run asynchronous code. A signature names no namespace, so only names an application
    /// is unlikely to choose count.
    /// </summary>
    [GeneratedRegex(@"^(?:new )?(?:Task|ValueTask|TaskScheduler|TaskFactory|TaskCompletionSource|TaskContinuation|AwaitTaskContinuation|SynchronizationContextAwaitTaskContinuation|ContinuationTaskFrom\w*|ContinueWithTaskContinuation|StandardTaskContinuation|UnwrapPromise|(?:Configured)?(?:Value)?Task(?:Awaiter|Awaitable)|Async\w*MethodBuilder(?:Core)?|AsyncStateMachineBox|IAsyncStateMachineBox|ExecutionContext|ExceptionDispatchInfo|ThreadPoolWorkQueue|PortableThreadPool|WindowsThreadPool|QueueUserWorkItemCallback\w*|TimerQueue\w*|SocketAsyncEngine|SocketAsyncEventArgs|SocketAsyncContext|ManualResetValueTaskSourceCore|RuntimeMethodHandle|RuntimeMethodInfo|MethodBaseInvoker|MethodInvoker|ThreadHelper|StartHelper)(?:<[^>]*>+)?\.|^WorkerThread\.WorkerThreadStart$")]
    private static partial Regex DotNetRuntimeMethod();
}
