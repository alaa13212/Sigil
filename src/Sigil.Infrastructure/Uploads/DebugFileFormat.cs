using System.Text.RegularExpressions;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Uploads;

/// <summary>Tells the format of a debug file by its first bytes, as their names say little.</summary>
internal static partial class DebugFileFormat
{
    public const int BytesNeeded = 32;

    public static DebugFileKind? Detect(ReadOnlySpan<byte> start, string name)
    {
        if (ProguardName().IsMatch(name)) return DebugFileKind.ProguardMapping;
        if (start.StartsWith("\u007FELF"u8)) return DebugFileKind.Elf;
        if (IsMachO(start)) return DebugFileKind.MachO;
        if (start.StartsWith("Microsoft C/C++ MSF 7.00"u8)) return DebugFileKind.Pdb;
        if (start.StartsWith("BSJB"u8)) return DebugFileKind.PortablePdb;
        if (start.StartsWith("MZ"u8)) return DebugFileKind.Pe;
        if (start.StartsWith("\0asm"u8)) return DebugFileKind.Wasm;
        if (start.StartsWith("SYSB"u8)) return DebugFileKind.SourceBundle;
        if (start.StartsWith("MODULE "u8)) return DebugFileKind.Breakpad;
        if (start.StartsWith("BCSymbolMap"u8)) return DebugFileKind.BcSymbolMap;
        if (start.StartsWith("<?xml"u8) || start.StartsWith("bplist"u8)) return DebugFileKind.UuidMap;
        if (start.StartsWith("{"u8)) return DebugFileKind.Il2Cpp;
        return null;
    }

    private static bool IsMachO(ReadOnlySpan<byte> start) =>
        start is [0xFE, 0xED, 0xFA, 0xCE or 0xCF, ..] or [0xCE or 0xCF, 0xFA, 0xED, 0xFE, ..] or [0xCA, 0xFE, 0xBA, 0xBE, ..];

    [GeneratedRegex(@"(^|/)proguard/[^/]+\.txt$", RegexOptions.IgnoreCase)]
    private static partial Regex ProguardName();
}
