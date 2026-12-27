namespace Sigil.Domain.Enums;

/// <summary>Format of a debug file. The numbers are stored.</summary>
public enum DebugFileKind
{
    /// <summary>Linux and Android.</summary>
    Elf = 0,

    /// <summary>Apple, which includes dSYM files.</summary>
    MachO = 1,

    /// <summary>Program or library of Windows.</summary>
    Pe = 2,

    /// <summary>Debug information of Windows.</summary>
    Pdb = 3,

    PortablePdb = 4,
    Breakpad = 5,
    Wasm = 6,

    /// <summary>The source code of a build.</summary>
    SourceBundle = 7,

    /// <summary>Names that Apple hid in a dSYM file.</summary>
    BcSymbolMap = 8,

    /// <summary>Says which dSYM file a <see cref="BcSymbolMap"/> is for.</summary>
    UuidMap = 9,

    /// <summary>Leads from the C++ code that Unity generated back to the lines in C#.</summary>
    Il2Cpp = 10,

    /// <summary>Names that ProGuard or R8 replaced in an Android app.</summary>
    ProguardMapping = 11,
}
