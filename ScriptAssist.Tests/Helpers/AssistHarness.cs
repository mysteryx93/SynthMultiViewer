using HanumanInstitute.ScriptAssist.AviSynth;
using HanumanInstitute.ScriptAssist.VapourSynth;
using Moq;

namespace HanumanInstitute.ScriptAssist.Tests;

internal static class AssistHarness
{
    internal static readonly IReadOnlyList<Symbol> Vs =
    [
        new("core.std.Crop", ["clip:vnode", "left:int:opt", "right:int:opt"], ReturnType: "clip:vnode;"),
        new("core.std.BlankClip",
            ["clip:vnode:opt", "width:int:opt", "height:int:opt", "format:int:opt", "color:float[]:opt"],
            ReturnType: "clip:vnode;"),
        new("core.rife.RIFE", ["clip:vnode", "model:int:opt"], ReturnType: "clip:vnode;"),
        new("core.std.SelectEvery", ["clip:vnode", "cycle:int", "offsets:int[]"], ReturnType: "clip:vnode;"),
        new("core.svp1.Super", ["clip:vnode"], ReturnType: "clip:vnode;clip:vnode;"),
        new("core.std.AudioTrim", ["clip:anode", "first:int:opt"], ReturnType: "clip:anode;")
    ];

    internal static IVapourSynthNativeCatalog VsNative(params VapourSynthFunction[] functions)
    {
        var native = new Mock<IVapourSynthNativeCatalog>();
        native.Setup(n => n.Read()).Returns(functions);
        return native.Object;
    }

    internal static IAviSynthNativeCatalog AvsNative(params AviSynthFilter[] filters)
    {
        var native = new Mock<IAviSynthNativeCatalog>();
        native.Setup(n => n.Read()).Returns(filters);
        return native.Object;
    }

    internal static IScriptDirectory NoScripts()
    {
        var folders = new Mock<IScriptDirectory>();
        folders.Setup(d => d.Roots()).Returns([]);
        folders.Setup(d => d.Files(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>())).Returns([]);
        folders.Setup(d => d.TryRead(It.IsAny<string>())).Returns((string?)null);
        return folders.Object;
    }

    internal static ScriptLanguageFactory Languages(
        IVapourSynthNativeCatalog? vapoursynth = null,
        IAviSynthNativeCatalog? avisynth = null,
        IIncludeSource? vapoursynthIncludes = null,
        IIncludeSource? avisynthIncludes = null,
        IScriptDirectory? autoload = null,
        IPackageDirectory? packages = null) =>
        new(vapoursynth ?? VsNative(), avisynth ?? AvsNative(), autoload ?? NoScripts(),
            vapoursynthIncludes, avisynthIncludes, packages);

    internal static CatalogCache Catalog(params Symbol[] symbols) => new(new FakeSymbolSource(symbols));

    internal static IIncludeSource Includes(Func<string, string?, IncludeFile?> read)
    {
        var source = new Mock<IIncludeSource>();
        source.Setup(s => s.Read(It.IsAny<string>(), It.IsAny<string?>())).Returns(read);
        return source.Object;
    }

    internal static IIncludeSource Includes(string name, string text) =>
        FilesReader(new Dictionary<string, string> { [name] = text });

    internal static LanguageService VsService(IIncludeSource? read = null) =>
        new(new VapourSynthLanguage(read), Catalog());

    internal static LanguageService AvsService(IIncludeSource? read = null) =>
        new(new AviSynthLanguage(read), Catalog());

    internal static IIncludeSource HavsReader(string? text) =>
        FilesReader(text == null ? [] : new Dictionary<string, string> { ["havsfunc"] = text });

    internal static IIncludeSource FilesReader(IReadOnlyDictionary<string, string> files) =>
        Includes((specifier, _) => files.TryGetValue(specifier, out var text)
            ? new IncludeFile("/plugins/" + specifier.TrimStart('.') + ".py", text)
            : null);
}
