using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Symbolication;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;

namespace Sigil.Infrastructure.Tests.Symbolication;

/// <summary>What Sigil makes of the answers of Symbolicator. They have the form that version 26.12.2 sends.</summary>
[Collection(DbCollection)]
public class SymbolicatorTests(TestDatabaseFixture fixture)
{
    private sealed class FakeSymbolicator : HttpMessageHandler
    {
        public List<(string Path, string Body)> Requests { get; } = [];
        public Queue<(HttpStatusCode Status, string Body)> Answers { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (Answers.Count == 0) throw new HttpRequestException("Connection refused");

            var (status, body) = Answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private readonly FakeSymbolicator _service = new();
    private DateTime _now = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private EventSymbolicator Create(SigilDbContext ctx, string? url = "http://symbolicator:3021", IFileStorage? storage = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => Ctx());
        var http = Substitute.For<IHttpClientFactory>();
        http.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_service, false));
        var clock = Substitute.For<IDateTime>();
        clock.UtcNow.Returns(_ => _now);
        var client = new SymbolicatorClient(http, services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), new SymbolicatorAccess(),
            Options.Create(new SymbolicatorOptions { Url = url }), clock, NullLogger<SymbolicatorClient>.Instance);
        return new EventSymbolicator(
            [new NativeSymbolicator(client), new JvmSymbolicator(client), new MinidumpSymbolicator(client, ctx, storage ?? Substitute.For<IFileStorage>(), clock)],
            NullLogger<EventSymbolicator>.Instance);
    }

    private void Answer(string body, HttpStatusCode status = HttpStatusCode.OK) => _service.Answers.Enqueue((status, body));

    private static JsonObject Exception(string json) => JsonNode.Parse(json)!["exception"]!["values"]![0]!.AsObject();

    private static IEnumerable<string> Frames(string json) =>
        Exception(json)["stacktrace"]!["frames"]!.AsArray().Select(f => $"{f!["function"]} {f["filename"]}:{f["lineno"]} {f["in_app"]}");

    private const string NativeEvent = """
        {"event_id":"x","platform":"native","exception":{"values":[{"type":"SIGSEGV","mechanism":{"type":"signalhandler","meta":{"signal":{"number":11}}},
          "stacktrace":{"registers":{"rip":"0x3"},"frames":[{"instruction_addr":"0x1"},{"function":"managed","filename":"a.cs"},{"instruction_addr":"0x2"},{"instruction_addr":"0x3"}]}}]},
          "debug_meta":{"images":[{"type":"elf","code_file":"/app/shop","debug_id":"ddbee9fa-0a9c-2de1-a39e-614eea7da4df"},{"type":"sourcemap","debug_id":"b"}]}}
        """;

    [Fact]
    public async Task NativeFrames_BecomeFunctionsWithTheInlinedOnes()
    {
        // The innermost frame is number 0
        Answer("""{"status":"pending","request_id":"7"}""");
        Answer("""
            {"status":"completed","stacktraces":[{"frames":[
              {"status":"symbolicated","original_index":0,"instruction_addr":"0x3","package":"/app/shop","function":"applyDiscount","filename":"cart.cpp","lineno":10,"context_line":"return total - *discount;"},
              {"status":"symbolicated","original_index":0,"instruction_addr":"0x3","package":"/app/shop","function":"checkout","filename":"cart.cpp","lineno":15},
              {"status":"symbolicated","original_index":1,"instruction_addr":"0x2","package":"/app/shop","function":"grow","filename":"vector.tcc","abs_path":"/usr/include/c++/12/vector.tcc","lineno":5},
              {"status":"missing","original_index":2,"instruction_addr":"0x1","package":"/usr/lib/libc.so.6","lineno":0}
            ]}],"modules":[
              {"debug_status":"found","code_file":"/app/shop","debug_id":"ddbee9fa-0a9c-2de1-a39e-614eea7da4df"},
              {"debug_status":"missing","code_file":"/usr/lib/libc.so.6","debug_id":"1"},
              {"debug_status":"unused","code_file":"/app/libother.so","debug_id":"2"},
              {"debug_status":"missing","code_file":"/app/libgame.so","debug_id":"3"}]}
            """);
        await using var ctx = Ctx();
        int projectId = (await TestHelper.CreateProjectAsync(ctx)).Id;

        var result = await Create(ctx).SymbolicateAsync(projectId, NativeEvent);

        Frames(result.Json).Should().Equal(" libc.so.6: false", "managed a.cs: ", "grow vector.tcc:5 false", "checkout cart.cpp:15 true", "applyDiscount cart.cpp:10 true");
        result.Missing.Should().Equal(new MissingSymbol("libgame.so", "3", SymbolKind.DebugFile));

        _service.Requests.Select(r => r.Path).Should().Equal("/symbolicate", "/requests/7");
        var sent = JsonNode.Parse(_service.Requests[0].Body)!;
        sent["signal"]!.GetValue<int>().Should().Be(11);
        sent["modules"]!.AsArray().Should().ContainSingle();
        sent["stacktraces"]![0]!["frames"]!.AsArray().Select(f => f!["instruction_addr"]!.GetValue<string>()).Should().Equal("0x3", "0x2", "0x1");
        sent["options"]!["frame_order"]!.GetValue<string>().Should().Be("callee_first");
        sent["sources"]!.AsArray().Should().ContainSingle().Which!["url"]!.GetValue<string>().Should().Be($"http://sigil:8080/api/symbolicator/{projectId}/files?newest=0");
    }

    [Fact]
    public async Task UnityFrame_KeepsItsNameInCSharp()
    {
        Answer("""{"status":"completed","stacktraces":[{"frames":[{"status":"symbolicated","original_index":0,"function":"Cart_Total_mE1D0","filename":"Assets/Cart.cs","lineno":11}]}],"modules":[]}""");
        await using var ctx = Ctx();

        var result = await Create(ctx).SymbolicateAsync(1, """
            {"platform":"csharp","exception":{"values":[{"type":"NullReferenceException","stacktrace":{"frames":[{"function":"Cart.Total()","module":"Cart","instruction_addr":"0x1","addr_mode":"rel:0"}]}}]},
             "debug_meta":{"images":[{"type":"elf","debug_id":"a"}]}}
            """);

        Frames(result.Json).Should().ContainSingle().Which.Should().StartWith("Cart.Total() Assets/Cart.cs:11");
    }

    [Fact]
    public async Task ObfuscatedNames_AreRestored_AndRestoredAgainFromTheOriginals()
    {
        const string answer = """
            {"status":"completed","exceptions":[{"type":"EmptyCartException","module":"com.shop"}],"stacktraces":[{"frames":[
              {"index":0,"function":"main","module":"com.shop.Main","filename":"Main.java","lineno":9},
              {"index":1,"function":"charge","module":"com.shop.Checkout","filename":"Checkout.java","lineno":17},
              {"index":1,"function":"validate","module":"com.shop.Checkout","filename":"Checkout.java","lineno":22}]}],"errors":[]}
            """;
        Answer(answer);
        Answer(answer);
        await using var ctx = Ctx();
        var id = Guid.NewGuid();
        string json = $$$"""
            {"platform":"java","exception":{"values":[{"type":"a","module":"x","stacktrace":{"frames":[
              {"function":"main","module":"com.shop.Main","filename":"SourceFile","lineno":3},{"function":"b","module":"x.b","filename":"SourceFile","lineno":-2}]}}]},
             "debug_meta":{"images":[{"type":"proguard","uuid":"{{{id}}}"}]}}
            """;

        string once = (await Create(ctx).SymbolicateAsync(1, json)).Json;
        string twice = (await Create(ctx).SymbolicateAsync(1, once)).Json;

        twice.Should().Be(once);
        Frames(once).Should().Equal("main Main.java:9 ", "charge Checkout.java:17 ", "validate Checkout.java:22 ");
        Exception(once)["type"]!.GetValue<string>().Should().Be("EmptyCartException");
        Exception(once)["raw_type"]!.GetValue<string>().Should().Be("a");
        _service.Requests.Should().OnlyContain(r => r.Path == "/symbolicate-jvm");
        foreach (var request in _service.Requests)
        {
            var frame = JsonNode.Parse(request.Body)!["stacktraces"]![0]!["frames"]![1]!;
            frame["function"]!.GetValue<string>().Should().Be("b");
            frame["lineno"].Should().BeNull("native methods have a negative line");
        }
    }

    [Fact]
    public async Task MissingMapping_IsNamed()
    {
        var id = Guid.NewGuid();
        Answer($$$"""{"status":"completed","exceptions":[],"stacktraces":[],"errors":[{"uuid":"{{{id}}}","type":"missing"}]}""");
        await using var ctx = Ctx();

        var result = await Create(ctx).SymbolicateAsync(1, $$$"""{"debug_meta":{"images":[{"type":"proguard","uuid":"{{{id}}}"}]}}""");

        result.Missing.Should().Equal(new MissingSymbol("mapping.txt", id.ToString(), SymbolKind.ProguardMapping));
    }

    [Fact]
    public async Task Minidump_BecomesTheStackTraceOfTheCrashedThread()
    {
        await using var ctx = Ctx();
        int projectId = (await TestHelper.CreateProjectAsync(ctx)).Id;
        string eventId = Guid.NewGuid().ToString("N");
        ctx.EventAttachments.Add(new EventAttachment { ProjectId = projectId, EventId = eventId, Kind = AttachmentKind.Minidump, Name = "a.dmp", StorageKey = eventId, ReceivedAt = _now });
        await ctx.SaveChangesAsync();
        var storage = Substitute.For<IFileStorage>();
        storage.OpenAsync(eventId, Arg.Any<CancellationToken>()).Returns(_ => new MemoryStream("MDMP"u8.ToArray()));
        Answer("""
            {"status":"completed","crashed":true,"crash_reason":"SIGSEGV / SEGV_MAPERR / 0x10","system_info":{"os_name":"Linux","os_version":"6","cpu_arch":"arm64"},
             "stacktraces":[
               {"thread_id":1,"is_requesting":false,"frames":[{"status":"missing","original_index":0,"package":"/app/shop"}]},
               {"thread_id":2,"is_requesting":true,"frames":[{"status":"symbolicated","original_index":0,"package":"/app/shop","function":"sell","lineno":3},{"status":"symbolicated","original_index":1,"package":"/app/shop","function":"main","lineno":9}]}],
             "modules":[]}
            """);

        var result = await Create(ctx, storage: storage).SymbolicateAsync(projectId,
            $$$"""{"event_id":"{{{Guid.Parse(eventId)}}}","exception":{"values":[{"type":"Minidump","mechanism":{"type":"minidump"}}]}}""");

        Exception(result.Json)["type"]!.GetValue<string>().Should().Be("SIGSEGV / SEGV_MAPERR");
        Frames(result.Json).Should().Equal("main shop:9 true", "sell shop:3 true");
        var json = JsonNode.Parse(result.Json)!;
        json["extra"]!["crash_address"]!.GetValue<string>().Should().Be("0x10");
        json["threads"]!["values"]!.AsArray().Should().ContainSingle().Which!["id"]!.GetValue<int>().Should().Be(1);
        json["contexts"]!["os"]!["name"]!.GetValue<string>().Should().Be("Linux");
        _service.Requests.Should().ContainSingle().Which.Body.Should().Contain("MDMP").And.Contain("\"native\"");
    }

    [Fact]
    public async Task MinidumpThatWasRefused_IsNotWaitedForLong()
    {
        await using var ctx = Ctx();
        const string json = """{"event_id":"x","exception":{"values":[{"type":"Minidump","mechanism":{"type":"minidump"}}]}}""";

        var result = await Create(ctx).SymbolicateAsync(1, json, _now.AddSeconds(-10));

        result.Json.Should().Be(json);
        _service.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ServiceThatIsDown_LetsEventsThrough_AndIsAskedAgainAfterAMinute()
    {
        await using var ctx = Ctx();
        var symbolicator = Create(ctx);

        for (int i = 0; i < 3; i++)
        {
            var result = await symbolicator.SymbolicateAsync(1, NativeEvent);
            result.Json.Should().Be(NativeEvent);
            result.Missing.Should().ContainSingle().Which.Kind.Should().Be(SymbolKind.Service);
        }

        _service.Requests.Should().ContainSingle("it is not asked again for each event");
        _now = _now.AddMinutes(1);
        Answer("""{"status":"completed","stacktraces":[],"modules":[]}""");
        (await symbolicator.SymbolicateAsync(1, NativeEvent)).Missing.Should().BeEmpty();
    }

    [Fact]
    public async Task RefusedRequest_StopsNothing()
    {
        await using var ctx = Ctx();
        var symbolicator = Create(ctx);
        Answer("bad", HttpStatusCode.BadRequest);
        Answer("""{"status":"completed","stacktraces":[],"modules":[]}""");

        (await symbolicator.SymbolicateAsync(1, NativeEvent)).Json.Should().Be(NativeEvent);
        (await symbolicator.SymbolicateAsync(1, NativeEvent)).Json.Should().Be(NativeEvent);
        _service.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task WithoutTheService_NativeEventsStayAsTheyAre()
    {
        await using var ctx = Ctx();

        (await Create(ctx, url: null).SymbolicateAsync(1, NativeEvent)).Should().BeEquivalentTo(new SymbolicatedEvent(NativeEvent, []));
        _service.Requests.Should().BeEmpty();
    }

    private const string ReadableAnswer = """
        {"status":"completed","stacktraces":[{"frames":[
          {"status":"symbolicated","original_index":0,"package":"/app/shop","function":"sell","filename":"cart.cpp","lineno":10},
          {"status":"symbolicated","original_index":1,"package":"/app/shop","function":"main","filename":"cart.cpp","lineno":15}]}],"modules":[]}
        """;

    [Theory]
    [InlineData(null)] // Symbolicator is down
    [InlineData("""{"status":"completed","stacktraces":[],"modules":[]}""")]
    [InlineData("""
        {"status":"completed","stacktraces":[{"frames":[{"status":"missing","original_index":0,"package":"/app/shop"},{"status":"missing","original_index":1,"package":"/app/shop"}]}],
         "modules":[{"debug_status":"missing","code_file":"/app/shop","debug_id":"1"}]}
        """)] // the file was deleted
    public async Task ReadableEvent_StaysReadable_WhenItIsProcessedAgain(string? answer)
    {
        await using var ctx = Ctx();
        Answer(ReadableAnswer);
        string readable = (await Create(ctx).SymbolicateAsync(1, NativeEvent)).Json;

        if (answer is not null) Answer(answer);
        var again = await Create(ctx).SymbolicateAsync(1, readable);

        Frames(again.Json).Should().Equal(Frames(readable)).And.Contain("sell cart.cpp:10 true");
        Exception(again.Json)["raw_stacktrace"]!["frames"]!.AsArray().Should().HaveCount(4, "the original is still needed");
        Answer(ReadableAnswer.Replace("sell", "sold"));
        Frames((await Create(ctx).SymbolicateAsync(1, again.Json)).Json).Should().Contain("sold cart.cpp:10 true");
    }

    [Fact]
    public async Task ReadableNames_StayWhenSymbolicatorIsDown()
    {
        await using var ctx = Ctx();
        string json = $$$"""
            {"platform":"java","exception":{"values":[{"type":"EmptyCartException","raw_type":"a","module":"com.shop","raw_module":"x",
              "stacktrace":{"frames":[{"function":"charge","module":"com.shop.Checkout"}]},"raw_stacktrace":{"frames":[{"function":"b","module":"x.b"}]}}]},
             "debug_meta":{"images":[{"type":"proguard","uuid":"{{{Guid.NewGuid()}}}"}]}}
            """;

        var result = await Create(ctx).SymbolicateAsync(1, json);

        JsonNode.DeepEquals(JsonNode.Parse(result.Json), JsonNode.Parse(json)).Should().BeTrue();
        result.Missing.Should().ContainSingle().Which.Kind.Should().Be(SymbolKind.Service);
    }

    [Fact]
    public async Task ReadableMinidump_StaysReadable_WhenItsFileWasDeleted()
    {
        await using var ctx = Ctx();
        int projectId = (await TestHelper.CreateProjectAsync(ctx)).Id;
        string eventId = Guid.NewGuid().ToString("N");
        ctx.EventAttachments.Add(new EventAttachment { ProjectId = projectId, EventId = eventId, Kind = AttachmentKind.Minidump, Name = "a.dmp", StorageKey = eventId, ReceivedAt = _now });
        await ctx.SaveChangesAsync();
        var storage = Substitute.For<IFileStorage>();
        storage.OpenAsync(eventId, Arg.Any<CancellationToken>()).Returns(_ => new MemoryStream("MDMP"u8.ToArray()));
        Answer("""{"status":"completed","crash_reason":"SIGSEGV","stacktraces":[{"thread_id":2,"is_requesting":true,"frames":[{"status":"symbolicated","package":"/app/shop","function":"sell","lineno":3}]}],"modules":[]}""");
        string readable = (await Create(ctx, storage: storage).SymbolicateAsync(projectId,
            $$$"""{"event_id":"{{{eventId}}}","exception":{"values":[{"type":"Minidump","mechanism":{"type":"minidump"}}]}}""")).Json;

        Answer("""
            {"status":"completed","crash_reason":"SIGSEGV","stacktraces":[{"thread_id":2,"is_requesting":true,"frames":[{"status":"missing","package":"/app/shop"}]}],
             "modules":[{"debug_status":"missing","code_file":"/app/shop","debug_id":"1"}]}
            """);
        var again = await Create(ctx, storage: storage).SymbolicateAsync(projectId, readable);

        again.Json.Should().Be(readable);
        Frames(again.Json).Should().Equal("sell shop:3 true");
        again.Missing.Should().ContainSingle();
    }
}
