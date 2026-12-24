using System.Net;
using System.Text;

namespace Sigil.Cli.Tests;

/// <summary>Runs commands against canned answers, with settings in a folder of its own.</summary>
internal sealed class CliHarness : HttpMessageHandler
{
    public static readonly DateTimeOffset Now = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sigil-cli-tests", Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = [];
    private readonly Queue<string> _typed = [];

    public Dictionary<string, string?> Variables { get; } = new() { ["SIGIL_URL"] = "https://sigil.test", ["SIGIL_TOKEN"] = "token" };
    public List<HttpRequestMessage> Requests { get; } = [];
    public List<string> Bodies { get; } = [];
    public List<Uri> Opened { get; } = [];
    public bool InputRedirected { get; set; } = true;
    public int? Width { get; set; }
    public SettingsStore Settings => new(Path.Combine(_folder, "sigil", "config.json"));

    public CliHarness Answer(string path, string json, HttpStatusCode status = HttpStatusCode.OK) =>
        Answer(path, () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    public CliHarness Answer(string path, Func<HttpResponseMessage> answer)
    {
        _answers[path] = answer;
        return this;
    }

    public CliHarness Type(params string[] lines)
    {
        foreach (var line in lines) _typed.Enqueue(line);
        return this;
    }

    public async Task<(int Code, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        var app = new CliApp(new CliEnvironment
        {
            Output = output,
            Error = error,
            Http = this,
            Settings = Settings,
            Variable = name => Variables.GetValueOrDefault(name),
            Prompt = (_, _) => _typed.TryDequeue(out var line) ? line : null,
            InputRedirected = InputRedirected,
            OpenBrowser = Opened.Add,
            MachineName = "laptop",
            Width = Width,
            Time = new FixedTime(),
        });
        var code = await app.RunAsync(args);
        return (code, output.ToString(), error.ToString());
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        return _answers.TryGetValue(request.RequestUri!.AbsolutePath, out var answer)
            ? answer()
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    protected override void Dispose(bool disposing)
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        base.Dispose(disposing);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;

        /// <summary>Waiting takes no time.</summary>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
