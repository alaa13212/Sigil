using Sigil.Application.Services;

namespace Sigil.Application.Models.Events;

public enum FrameGroupKind
{
    /// <summary>Frames to read.</summary>
    Shown,

    /// <summary>Frames of libraries, between those of the application.</summary>
    Framework,

    /// <summary>The logging library that reported the event.</summary>
    Logging,

    /// <summary>Thread pools, async machinery and the like.</summary>
    Runtime,

    /// <summary>The end of a long trace.</summary>
    Rest,
}

/// <param name="Frames">Consecutive frames, the innermost first.</param>
public sealed record StackFrameGroup(FrameGroupKind Kind, IReadOnlyList<StackFrameResponse> Frames)
{
    public bool IsFolded => Kind != FrameGroupKind.Shown;
}

/// <summary>What a stack trace shows at first and what it folds, so that the frames worth reading stand out.</summary>
/// <param name="Probable">Frames that are likely the application's, when the SDK marked none.</param>
/// <param name="Start">The frame to read first when nothing else tells, or <c>null</c>.</param>
public sealed record StackTraceOutline(
    IReadOnlyList<StackFrameGroup> Groups,
    IReadOnlySet<StackFrameResponse> Probable,
    StackFrameResponse? Start = null)
{
    private const int TopFrames = 10;
    private const int MinFoldedFrames = 3;

    /// <summary>A trace this short is read as a whole.</summary>
    private const int ShortTrace = 3;

    private static readonly IReadOnlySet<StackFrameResponse> None = new HashSet<StackFrameResponse>();

    /// <summary>Two frames of a recursion are equal, but not the same.</summary>
    private static HashSet<StackFrameResponse> NewSet(IEnumerable<StackFrameResponse> frames) => new(frames, ReferenceEqualityComparer.Instance);

    /// <param name="frames">The trace, the innermost frame first.</param>
    /// <param name="foldFramework">Folds the libraries around the frames the SDK marked as the application's.</param>
    public static StackTraceOutline Of(IReadOnlyList<StackFrameResponse> frames, bool foldFramework)
    {
        if (!frames.Any(f => f.InApp)) return WithoutApplicationFrames(frames);

        return new StackTraceOutline(foldFramework
            ? Runs(frames, f => f.InApp ? FrameGroupKind.Shown : FrameGroupKind.Framework)
            : [new StackFrameGroup(FrameGroupKind.Shown, frames)], None);
    }

    private static StackTraceOutline WithoutApplicationFrames(IReadOnlyList<StackFrameResponse> frames)
    {
        var origins = new Dictionary<StackFrameResponse, FrameOrigin>(ReferenceEqualityComparer.Instance);
        foreach (var frame in frames)
            origins[frame] = FrameOrigins.Of(frame.Module, frame.Filename, frame.Function);

        var probable = NewSet(frames.Where(f => origins[f] == FrameOrigin.ProbablyApplication));
        if (frames.Count <= ShortTrace || frames.All(f => origins[f] is FrameOrigin.Logging or FrameOrigin.Runtime))
            return new StackTraceOutline(FoldRest(frames, [new StackFrameGroup(FrameGroupKind.Shown, frames)], null), probable);

        // A logged event starts inside of the logging library, which is not where to look
        var logging = frames.TakeWhile(f => origins[f] == FrameOrigin.Logging).Count();
        var groups = new List<StackFrameGroup>();
        if (logging > 0)
            groups.Add(new StackFrameGroup(FrameGroupKind.Logging, [.. frames.Take(logging)]));

        foreach (var run in Runs([.. frames.Skip(logging)], f => origins[f] == FrameOrigin.Runtime ? FrameGroupKind.Runtime : FrameGroupKind.Shown))
        {
            // Folding a single frame saves nothing
            var group = run is { IsFolded: true, Frames.Count: 1 } ? run with { Kind = FrameGroupKind.Shown } : run;
            if (group.Kind == FrameGroupKind.Shown && groups.Count > 0 && groups[^1].Kind == FrameGroupKind.Shown)
                groups[^1] = groups[^1] with { Frames = [.. groups[^1].Frames, .. group.Frames] };
            else
                groups.Add(group);
        }

        var firstProbable = frames.FirstOrDefault(probable.Contains);
        var start = firstProbable ?? frames.First(f => origins[f] is not (FrameOrigin.Logging or FrameOrigin.Runtime));
        return new StackTraceOutline(FoldRest(frames, groups, firstProbable), probable, start);
    }

    /// <summary>Folds what follows the first frames of a long trace, but not before <paramref name="keep"/> has been shown.</summary>
    private static List<StackFrameGroup> FoldRest(IReadOnlyList<StackFrameResponse> frames, List<StackFrameGroup> groups, StackFrameResponse? keep)
    {
        var result = new List<StackFrameGroup>();
        var shown = 0;
        var passed = 0;
        var isKept = keep is null;

        foreach (var group in groups)
        {
            if (group.IsFolded)
            {
                if (shown >= TopFrames && isKept) break;
                result.Add(group);
                passed += group.Frames.Count;
                continue;
            }

            var taken = 0;
            foreach (var frame in group.Frames)
            {
                if (shown >= TopFrames && isKept) break;
                isKept |= ReferenceEquals(frame, keep);
                shown++;
                taken++;
            }

            if (taken > 0) result.Add(group with { Frames = [.. group.Frames.Take(taken)] });
            passed += taken;
            if (taken < group.Frames.Count) break;
        }

        if (passed == frames.Count) return result;
        if (frames.Count - passed < MinFoldedFrames) return groups;

        result.Add(new StackFrameGroup(FrameGroupKind.Rest, [.. frames.Skip(passed)]));
        return result;
    }

    private static List<StackFrameGroup> Runs(IReadOnlyList<StackFrameResponse> frames, Func<StackFrameResponse, FrameGroupKind> kindOf)
    {
        var groups = new List<StackFrameGroup>();
        var current = new List<StackFrameResponse>();
        foreach (var frame in frames)
        {
            if (current.Count > 0 && kindOf(current[^1]) != kindOf(frame))
            {
                groups.Add(new StackFrameGroup(kindOf(current[^1]), current));
                current = [];
            }
            current.Add(frame);
        }

        if (current.Count > 0) groups.Add(new StackFrameGroup(kindOf(current[^1]), current));
        return groups;
    }
}
