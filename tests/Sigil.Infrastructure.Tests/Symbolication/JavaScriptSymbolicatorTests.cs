using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sigil.Application.Interfaces;
using Sigil.Domain.Entities;
using Sigil.Domain.Ingestion;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Services;
using Sigil.Infrastructure.Symbolication;
using Sigil.Infrastructure.Tests.Fixtures;
using Sigil.Infrastructure.Tests.Persistence;

namespace Sigil.Infrastructure.Tests.Symbolication;

[Collection(DbCollection)]
public class JavaScriptSymbolicatorTests(TestDatabaseFixture fixture)
{
    /// <summary>Made by esbuild, for <c>(()=>{function o(r){throw new Error("boom "+r)}function n(){o(1),o(2)}n();})();</c></summary>
    private const string Map = """
        {"version":3,"sources":["webpack://shop/./src/app.ts"],"sourcesContent":["export function fail(n: number) {\n  throw new Error(\"boom \" + n);\n}\nfunction start() { fail(1); fail(2); }\nstart();\n"],"mappings":"MAAO,SAASA,EAAKC,EAAW,CAC9B,MAAM,IAAI,MAAM,QAAUA,CAAC,CAC7B,CACA,SAASC,GAAQ,CAAEF,EAAK,CAAC,EAAGA,EAAK,CAAC,CAAG,CACrCE,EAAM","names":["fail","n","start"]}
        """;

    private const string File = "https://shop.example/js/app.js";

    private SigilDbContext Ctx() => TestHelper.CreateContext(fixture.ConnectionString);

    private EventSymbolicator Create()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => Ctx());
        services.AddSingleton<ICompressionService, GzipCompressionService>();
        var resolver = new SourceMapResolver(services.BuildServiceProvider(), new MemoryCache(new MemoryCacheOptions()));
        return new EventSymbolicator([new JavaScriptSymbolicator(resolver)], NullLogger<EventSymbolicator>.Instance);
    }

    private async Task<int> ProjectWithMapAsync(Guid debugId, string map = Map)
    {
        await using var ctx = Ctx();
        var project = await TestHelper.CreateProjectAsync(ctx);
        await AddMapAsync(project.Id, debugId, map);
        return project.Id;
    }

    private async Task AddMapAsync(int projectId, Guid debugId, string map = Map)
    {
        await using var ctx = Ctx();
        ctx.SourceMaps.Add(new SourceMap { ProjectId = projectId, DebugId = debugId, MinifiedFilePath = "~/js/app.js", CompressedMapData = new GzipCompressionService().CompressString(map), UploadedAt = DateTime.UtcNow });
        await ctx.SaveChangesAsync();
    }

    private static string Event(Guid debugId) => $$$"""
        {"event_id":"x","exception":{"values":[{"type":"Error","stacktrace":{"frames":[
          {"filename":"{{{File}}}","function":"?","in_app":true,"lineno":1,"colno":71},
          {"filename":"{{{File}}}","function":"n","in_app":true,"lineno":1,"colno":61},
          {"filename":"{{{File}}}","function":"o","in_app":true,"lineno":1,"colno":27,"context_line":"minified"}
        ]}}]},"debug_meta":{"images":[{"type":"sourcemap","code_file":"{{{File}}}","debug_id":"{{{debugId}}}"}]}}
        """;

    private static JsonElement Exception(string json) => JsonDocument.Parse(json).RootElement.GetProperty("exception").GetProperty("values")[0];

    private static List<JsonElement> Frames(string json, string trace = "stacktrace") => [.. Exception(json).GetProperty(trace).GetProperty("frames").EnumerateArray()];

    [Fact]
    public async Task Frames_GetTheirOriginalPlaceNameAndCode()
    {
        var debugId = Guid.NewGuid();
        int projectId = await ProjectWithMapAsync(debugId);

        var result = await Create().SymbolicateAsync(projectId, Event(debugId));

        result.Missing.Should().BeEmpty();
        var frames = Frames(result.Json);
        frames.Select(f => f.GetProperty("function").GetString()).Should().Equal("<anonymous>", "start", "fail");
        frames.Select(f => f.GetProperty("lineno").GetInt32()).Should().Equal(5, 4, 2);
        frames.Should().OnlyContain(f => f.GetProperty("filename").GetString() == "src/app.ts" && f.GetProperty("module").GetString() == "src/app" && f.GetProperty("in_app").GetBoolean());
        frames[2].GetProperty("context_line").GetString().Should().Be("  throw new Error(\"boom \" + n);");
        frames[2].GetProperty("pre_context").EnumerateArray().Select(l => l.GetString()).Should().Equal("export function fail(n: number) {");
        Frames(result.Json, "raw_stacktrace")[2].GetProperty("context_line").GetString().Should().Be("minified");
    }

    [Fact]
    public async Task MissingMap_IsNamed_AndAppliedWhenItArrives()
    {
        await using var ctx = Ctx();
        int projectId = (await TestHelper.CreateProjectAsync(ctx)).Id;
        var debugId = Guid.NewGuid();

        var before = await Create().SymbolicateAsync(projectId, Event(debugId));
        before.Json.Should().Be(Event(debugId));
        before.Missing.Should().Equal(new MissingSymbol("app.js", debugId.ToString(), SymbolKind.SourceMap));

        await AddMapAsync(projectId, debugId);
        var after = await Create().SymbolicateAsync(projectId, before.Json);
        after.Missing.Should().BeEmpty();
        Frames(after.Json)[2].GetProperty("function").GetString().Should().Be("fail");
    }

    [Fact]
    public async Task EventProcessedAgain_StartsFromTheOriginalFrames()
    {
        var debugId = Guid.NewGuid();
        int projectId = await ProjectWithMapAsync(debugId);

        string once = (await Create().SymbolicateAsync(projectId, Event(debugId))).Json;
        string twice = (await Create().SymbolicateAsync(projectId, once)).Json;

        Frames(twice).Select(f => f.GetRawText()).Should().Equal(Frames(once).Select(f => f.GetRawText()));
        Frames(twice, "raw_stacktrace")[0].GetProperty("lineno").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task LibraryCode_IsNotTheApp()
    {
        var debugId = Guid.NewGuid();
        int projectId = await ProjectWithMapAsync(debugId, Map.Replace("./src/app.ts", "./node_modules/lodash/lodash.js"));

        var result = await Create().SymbolicateAsync(projectId, Event(debugId));

        Frames(result.Json).Should().OnlyContain(f => !f.GetProperty("in_app").GetBoolean() && f.GetProperty("filename").GetString() == "node_modules/lodash/lodash.js");
    }

    [Theory]
    [InlineData("u.checkout", "checkout")]
    [InlineData("Cart.checkout", "Cart.checkout")]
    [InlineData("u.a", "<anonymous>")]
    [InlineData("o", "<anonymous>")]
    public async Task NameTheMapDoesNotKnow_StaysIfThePersonWroteIt(string minified, string expected)
    {
        var debugId = Guid.NewGuid();
        int projectId = await ProjectWithMapAsync(debugId);

        var result = await Create().SymbolicateAsync(projectId, Event(debugId).Replace("\"function\":\"?\"", $"\"function\":\"{minified}\""));

        Frames(result.Json)[0].GetProperty("function").GetString().Should().Be(expected);
    }

    [Fact]
    public async Task MapOfAnotherProject_IsNotUsed()
    {
        var debugId = Guid.NewGuid();
        await ProjectWithMapAsync(debugId);
        await using var ctx = Ctx();
        var other = await TestHelper.CreateProjectAsync(ctx);

        (await Create().SymbolicateAsync(other.Id, Event(debugId))).Missing.Should().ContainSingle();
    }

    [Theory]
    [InlineData("""{"debug_meta":null,"exception":"text"}""")]
    [InlineData("""{"debug_meta":{"images":[1,{"type":"sourcemap"}]},"exception":{"values":[null,{"stacktrace":{"frames":null}}]}}""")]
    [InlineData("""{"debug_meta":{},"a":1,"a":2}""")]
    [InlineData("""["debug_meta"]""")]
    public async Task OddEvents_StayAsTheyAre(string json)
    {
        var result = await Create().SymbolicateAsync(1, json);

        result.Json.Should().Be(json);
        result.Missing.Should().BeEmpty();
    }
}
