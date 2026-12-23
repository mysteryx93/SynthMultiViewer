using System.Diagnostics.CodeAnalysis;
using HanumanInstitute.ScriptAssist.AviSynth;
using HanumanInstitute.ScriptAssist.VapourSynth;
using Moq;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.Host;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class BrowseTests
{
    [Fact]
    public async Task BrowseAsync_AviSynthOverloadCaseVariation_KeepsFirstSignature()
    {
        var first = new Symbol("Probe", ["int width"], Group: "Plugin");
        var duplicate = new Symbol("Probe", ["INT WIDTH"], Group: "Plugin");
        var service = new LanguageService(new AviSynthLanguage(), Catalog([first, duplicate]));

        var groups = await service.BrowseAsync("", default);

        Assert.Equal(first.Signature, Assert.Single(Assert.Single(groups).Functions).Signature);
    }

    [Fact]
    public async Task BrowseAsync_NativePlugin_GroupsNamespace()
    {
        var factory = Languages(VsNative(new VapourSynthFunction("std", "Crop", "clip:vnode", "clip:vnode;",
            "VapourSynth Core Functions")));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);

        var std = Assert.Single(groups, g => g.Name == "std");
        var crop = Assert.Single(std.Functions, f => f.Name == "Crop");
        Assert.Equal("core.std.Crop()", crop.InsertText);
        Assert.Equal("VapourSynth Core Functions", std.Tip);
        Assert.Equal(BrowseGroupKind.Plugin, std.Kind);
    }

    [Fact]
    public async Task BrowseAsync_BufferDef_ListsThisFile()
    {
        const string text = "def Foo():\n    pass\n";
        var factory = Languages();

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var local = Assert.Single(groups, g => g.Name == "This file");
        var foo = Assert.Single(local.Functions, f => f.Name == "Foo");
        Assert.Equal("Foo()", foo.InsertText);
        Assert.Equal(0, foo.Offset);
        Assert.Equal(BrowseGroupKind.Local, local.Kind);
    }

    [Fact]
    public async Task BrowseAsync_ImportedAlias_UsesAlias()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "def Foo():\n    return 1\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var imported = Assert.Single(groups, g => g.Name == "h");
        Assert.Contains(imported.Functions, f => f.Name == "Foo" && f.InsertText == "h.Foo()");
        Assert.Equal("module /plugins/helper.py", imported.Tip);
        Assert.Equal(BrowseGroupKind.Module, imported.Kind);
        Assert.DoesNotContain(groups, g => g.Name == "helper");
    }

    [Fact]
    public async Task BrowseAsync_UnimportedPackage_ListsWithoutCompleting()
    {
        const string text = "import vapoursynth as vs\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["havsfunc"] = "def QTGMC():\n    return 1\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);
        var reply = await factory.Create(ScriptLanguage.VapourSynth)!
            .GetAsync(text, text.Length, CancellationToken.None);

        var havs = Assert.Single(groups, g => g.Name == "havsfunc");
        var qtgmc = Assert.Single(havs.Functions, f => f.Name == "QTGMC");
        Assert.Equal("havsfunc.QTGMC()", qtgmc.InsertText);
        Assert.Equal("module /plugins/havsfunc.py", havs.Tip);
        Assert.DoesNotContain(reply.Items, x => x.InsertionText == "QTGMC");
    }

    [Fact]
    public async Task BrowseAsync_VapourSynthModule_Skipped()
    {
        const string text = "import vapoursynth as vs\n";
        var factory = Languages();

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        Assert.DoesNotContain(groups, g => g.Name is "vs" or "vapoursynth");
    }

    [Fact]
    public async Task BrowseAsync_ImportedClass_ListsClassNotNested()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class Filter:\n    def apply(self):\n        pass\n\ndef Foo():\n    pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var imported = Assert.Single(groups, g => g.Name == "h");
        var filter = Assert.Single(imported.Functions, f => f.Name == "Filter");
        Assert.Equal("h.Filter", filter.InsertText);
        Assert.Equal("Class", filter.Signature);
        Assert.DoesNotContain("parameters unknown", filter.Signature, StringComparison.Ordinal);
        Assert.Contains(imported.Functions, f => f.Name == "Foo");
        Assert.DoesNotContain(imported.Functions, f => f.Name == "apply");
    }

    [Fact]
    public async Task BrowseAsync_ImportedClassInit_UsesConstructorParameters()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class Filter:\n    def __init__(self, clip):\n        pass\n    def apply(self):\n        pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var imported = Assert.Single(groups, g => g.Name == "h");
        var filter = Assert.Single(imported.Functions, f => f.Name == "Filter");
        Assert.Equal("Filter(clip)", filter.Signature);
        Assert.DoesNotContain(imported.Functions, f => f.Name == "apply");
    }

    [Fact]
    public async Task BrowseAsync_ImportedEnum_ListsTypeName()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class MotionMode(CustomIntEnum):\n    SAD = 0\n    COHERENCE = 1\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var imported = Assert.Single(groups, g => g.Name == "h");
        var mode = Assert.Single(imported.Functions, f => f.Name == "MotionMode");
        Assert.Equal("h.MotionMode", mode.InsertText);
        Assert.Equal(SymbolKind.Enum, mode.Kind);
        Assert.Equal("Enum: SAD | COHERENCE", mode.Signature);
        Assert.DoesNotContain("MotionMode", mode.Signature, StringComparison.Ordinal);
        Assert.DoesNotContain("parameters unknown", mode.Signature, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("KNOWN = 1\nclass Mode(Enum):\n    FIRST = 1\n    KNOWN == 1\n", "Enum: FIRST")]
    [InlineData("class Mode(Enum):\n    FIRST = SECOND = 1\n", "Enum: FIRST | SECOND")]
    [InlineData("class Mode(Enum): FIRST = 1; SECOND = 2\n", "Enum: FIRST | SECOND")]
    [InlineData("class Mode(Enum): FIRST = (\n    1\n); SECOND = 2\n", "Enum: FIRST | SECOND")]
    [InlineData("class Mode(Enum):\n    FIRST = 1\n    try: pass\n    finally: pass\n", "Enum: FIRST")]
    public async Task BrowseAsync_ImportedEnumAssignments_ListsDeclaredMembers(string source, string expected)
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "from enum import Enum\n" + source
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var mode = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "Mode");
        Assert.Equal(expected, mode.Signature);
    }

    [Fact]
    public async Task BrowseAsync_ImportedEnum_DocstringThenMembers()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] =
                "class _NoSubmoduleRepr:\n    def __repr__(self):\n        return 'x'\n\n" +
                "class Dither(_NoSubmoduleRepr, str, Enum):\n    \"\"\"\n    Enum for zimg.\n    \"\"\"\n" +
                "    NONE = 'none'\n    ORDERED = 'ordered'\n    RANDOM = 'random'\n    ERROR_DIFFUSION = 'error_diffusion'\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var dither = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "Dither");
        Assert.Equal("h.Dither", dither.InsertText);
        Assert.Equal(SymbolKind.Enum, dither.Kind);
        Assert.Equal("Enum: NONE | ORDERED | RANDOM | ERROR_DIFFUSION", dither.Signature);
    }

    [Fact]
    public async Task BrowseAsync_ImportedClassInit_MapsVideoNodeHint()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class Filter:\n    def __init__(self, clip: vs.VideoNode):\n        pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var filter = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "Filter");
        Assert.Equal("Filter(clip:VideoNode)", filter.Signature);
    }

    [Fact]
    public async Task BrowseAsync_ImportedClassInit_KeepsKeywordOnly()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class Preset:\n    def __init__(self, *, tr: int | None = None):\n        pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var preset = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "Preset");
        Assert.Contains("tr", preset.Signature, StringComparison.Ordinal);
        Assert.DoesNotContain("self", preset.Signature, StringComparison.Ordinal);
        Assert.DoesNotContain("parameters unknown", preset.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrowseAsync_ImportedTypedDict_InsertsQualifiedClass()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] =
                "class AnalyzeArgs(TypedDict, total=False):\n    blksize: int | None\n    search: SearchMode | None\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var args = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "AnalyzeArgs");
        Assert.Equal("h.AnalyzeArgs", args.InsertText);
        Assert.Equal("Class", args.Signature);
        Assert.Equal(SymbolKind.Namespace, args.Kind);
    }

    [Fact]
    public async Task BrowseAsync_ImportedDataclass_InsertsQualifiedClass()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "@dataclass\nclass NNEDI3:\n    nsize: int = 0\n    nns: int = 4\n    def apply(self):\n        pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var nnedi = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "NNEDI3");
        Assert.Equal("h.NNEDI3", nnedi.InsertText);
        Assert.Equal("Class", nnedi.Signature);
        Assert.Equal(SymbolKind.Namespace, nnedi.Kind);
        Assert.DoesNotContain(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "apply");
    }

    [Fact]
    public async Task BrowseAsync_GenericClassInit_UsesConstructorParameters()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class MixedScalerProcess[T: Scaler, *Ts](Base, abstract=True):\n    def __init__(self, *, function, **kwargs):\n        pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var mixed = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "MixedScalerProcess");
        Assert.Contains("function", mixed.Signature, StringComparison.Ordinal);
        Assert.DoesNotContain("self", mixed.Signature, StringComparison.Ordinal);
        Assert.DoesNotContain("parameters unknown", mixed.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrowseAsync_ImportedUnion_UnwrapsNone()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] =
                "def util(clip: vs.VideoNode, bitdepth: int | None = None) -> vs.VideoNode:\n    pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var util = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "util");
        Assert.Contains("clip:VideoNode", util.Signature, StringComparison.Ordinal);
        Assert.Contains("bitdepth:int", util.Signature, StringComparison.Ordinal);
        Assert.DoesNotContain("| None", util.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrowseAsync_ImportedNestedUnion_KeepsInnerPipe()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] =
                "def util(color_family: Iterable[VideoFormatLike | vs.ColorFamily] | None = None):\n    pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var util = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "util");
        Assert.Contains("Iterable[VideoFormatLike | vs.ColorFamily]", util.Signature, StringComparison.Ordinal);
        Assert.DoesNotContain("parameters unknown", util.Signature, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("class CustomEnum(Enum):\n    def from_param(self):\n        pass\n", "CustomEnum")]
    [InlineData("class Shape(ABC):\n    pass\n", "Shape")]
    [InlineData("class Fn(Protocol):\n    pass\n", "Fn")]
    [InlineData("class CustomIntEnum(int, CustomEnum, ReprEnum):\n    pass\n", "CustomIntEnum")]
    [InlineData("class Empty(_Hidden, str, Enum):\n    pass\n", "Empty")]
    [InlineData("class EnumABCMeta(EnumMeta, ABCMeta):\n    pass\n", "EnumABCMeta")]
    [InlineData("class Scaler(Kernel):\n    pass\n", "Scaler")]
    public async Task BrowseAsync_ImportedTypeName_HintsClass(string helper, string name)
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = helper
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var item = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == name);
        Assert.Equal("h." + name, item.InsertText);
        Assert.Equal("Class", item.Signature);
        Assert.DoesNotContain("parameters unknown", item.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrowseAsync_ImportedErrorClass_HintsClass()
    {
        const string text = "import helper as h\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class CustomValueError(CustomError, ValueError):\n    pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var error = Assert.Single(Assert.Single(groups, g => g.Name == "h").Functions, f => f.Name == "CustomValueError");
        Assert.Equal("h.CustomValueError", error.InsertText);
        Assert.Equal("Class", error.Signature);
    }

    [Fact]
    public async Task BrowseAsync_LaterPackage_LoadsAfterWorkBudget()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var heavy = "";
        for (var i = 0; i < IncludeCache<VapourSynthModuleParse>.ImportGraphLimit; i++)
        {
            files["m" + i] = "def F():\n    pass\n";
            heavy += "import m" + i + "\n";
        }
        files["heavy"] = heavy;
        files["late"] = "def Late():\n    pass\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(files), packages: new FakePackageDirectory("heavy", "late"));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "import vapoursynth as vs\n",
            CancellationToken.None);

        var late = Assert.Single(groups, g => g.Name == "late");
        Assert.Contains(late.Functions, f => f.Name == "Late");
    }

    [Fact]
    public async Task BrowseAsync_ManyUnresolvableImports_KeepsWarmPackageExports()
    {
        var package = string.Concat(Enumerable.Range(0, 2700).Select(i => $"import optional{i}\n")) +
            "from helper import Late\n";
        var reads = 0;
        var factory = Languages(vapoursynthIncludes: Includes(Read), packages: new FakePackageDirectory("wide"));
        await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        var coldReads = reads;
        IncludeFile? Read(string specifier, string? _)
        {
            Interlocked.Increment(ref reads);
            return specifier switch
            {
                "wide" => new IncludeFile("/wide.py", package),
                "helper" => new IncludeFile("/helper.py", "def Late():\n    pass\n"),
                _ => null
            };
        }

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);

        Assert.Equal(coldReads, reads);
        Assert.Contains(Assert.Single(groups, group => group.Name == "wide").Functions, row => row.Name == "Late");
    }

    [Fact]
    public async Task BrowseAsync_PackageReachedAtDepthLimit_ResolvesAgainAsRoot()
    {
        var limit = IncludeCache<VapourSynthModuleParse>.ImportDepthLimit;
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["shared"] = "from leaf import Found\n",
            ["leaf"] = "def Found(): pass\n",
        };
        for (var i = 0; i < limit - 1; i++)
        {
            var dependency = i == limit - 2 ? "shared" : "layer" + (i + 1);
            files["layer" + i] = "import " + dependency;
        }
        var factory = Languages(vapoursynthIncludes: FilesReader(files), packages: new FakePackageDirectory("layer0", "shared"));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);

        var shared = Assert.Single(groups, group => group.Name == "shared");
        Assert.Contains(shared.Functions, row => row.InsertText == "shared.Found()");
    }

    [Fact]
    public async Task BrowseAsync_AlternatingDocuments_UsesTheirOwnPackageRows()
    {
        const string leftPath = "/left/script.vpy";
        const string rightPath = "/right/script.vpy";
        var factory = Languages(vapoursynthIncludes: Includes(Read), packages: new FakePackageDirectory("local"));
        var rows = new List<string>();
        IncludeFile? Read(string name, string? path) => name != "local" ? null :
            path == leftPath ? new("/left/local.py", "def Left(): pass") :
            path == rightPath ? new("/right/local.py", "def Right(): pass") : null;

        foreach (var path in new[] { leftPath, rightPath, leftPath })
        {
            var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None, path);
            rows.Add(Assert.Single(Assert.Single(groups, group => group.Name == "local").Functions).InsertText);
        }

        Assert.Equal(["local.Left()", "local.Right()", "local.Left()"], rows);
    }

    [Fact]
    public async Task BrowseAsync_InstalledPackages_AreListedAgainAfterRefresh()
    {
        var directory = new FakePackageDirectory("first");
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["first"] = "def A(): pass\n",
            ["second"] = "def B(): pass\n"
        }), packages: directory);
        await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        directory.Names = ["second"];
        var warm = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "x = 1", CancellationToken.None);
        var reads = directory.Reads;

        factory.Refresh();
        var refreshed = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "x = 1", CancellationToken.None);

        Assert.Equal(1, reads);
        Assert.Equal("first", Assert.Single(warm, group => group.Kind == BrowseGroupKind.Module).Name);
        Assert.Equal("second", Assert.Single(refreshed, group => group.Kind == BrowseGroupKind.Module).Name);
    }

    [Fact]
    public async Task BrowseAsync_InstalledPackageAfterRefresh_ReplacesCachedRows()
    {
        var current = "def Before(): pass\n";
        var factory = Languages(vapoursynthIncludes: Includes(Read), packages: new FakePackageDirectory("pkg"));
        await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        current = "def After(): pass\n";
        factory.Refresh();
        IncludeFile? Read(string specifier, string? _) =>
            specifier == "pkg" ? new IncludeFile("/plugins/pkg.py", current) : null;

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);

        var row = Assert.Single(Assert.Single(groups, group => group.Name == "pkg").Functions);
        Assert.Equal("After", row.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BrowseAsync_RefreshWhilePackageLoads_DropsStaleResult(bool listing)
    {
        // The held operation, either listing the names or reading a file, has seen the old state before the refresh.
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var version = "Old";
        var directory = new Mock<IPackageDirectory>();
        var factory = Languages(vapoursynthIncludes: Includes(Read), packages: directory.Object);
        directory.Setup(x => x.Packages(It.IsAny<CancellationToken>())).Returns(() => Hold<string[]>(listing, ["pkg" + (listing ? version : "")]));
        var stale = factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            version = "New";
            factory.Refresh();
        }
        finally
        {
            release.Set();
        }
        await stale.WaitAsync(TimeSpan.FromSeconds(5));
        IncludeFile? Read(string specifier, string? _) => specifier.StartsWith("pkg", StringComparison.Ordinal)
            ? Hold(!listing, new IncludeFile($"/site/{specifier}.py", $"def {version}(): pass\n")) : null;
        T Hold<T>(bool held, T value)
        {
            if (held)
            {
                started.Set();
                release.Wait(TimeSpan.FromSeconds(10));
            }

            return value;
        }

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);

        var package = Assert.Single(groups, group => group.Kind == BrowseGroupKind.Module);
        Assert.Equal(listing ? "pkgNew.New()" : "pkg.New()", Assert.Single(package.Functions).InsertText);
    }

    [Fact]
    public async Task BrowseAsync_AviSynthGroups_LabelsAutoload()
    {
        const string text = "function Local(clip c) { c }\n";
        var factory = Languages(avisynth: AvsNative(
            new AviSynthFilter("Crop", "c[left]i", "InternalFunctions"),
            new AviSynthFilter("FFVideoSource", "s", "PluginFunctions"),
            new AviSynthFilter("QTGMC", "c", "UserFunctions")));

        var groups = await factory.BrowseAsync(ScriptLanguage.AviSynth, text, CancellationToken.None);

        Assert.Contains(Assert.Single(groups, g => g.Name == "Internal").Functions, f => f.Name == "Crop");
        Assert.Contains(Assert.Single(groups, g => g.Name == "Plugin").Functions, f => f.Name == "FFVideoSource");
        Assert.Contains(Assert.Single(groups, g => g.Name == "Autoload").Functions, f => f.Name == "QTGMC");
        var local = Assert.Single(Assert.Single(groups, g => g.Name == "This file").Functions);
        Assert.Equal("Local", local.Name);
        Assert.Equal("Local()", local.InsertText);
        Assert.Equal(0, local.Offset);
    }

    [Fact]
    public async Task BrowseAsync_WhenDisabled_ReturnsGroups()
    {
        var factory = Languages(VsNative(new VapourSynthFunction("std", "Crop", "clip:vnode", "clip:vnode;")));
        factory.IsEnabled = false;

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);

        Assert.Null(factory.Create(ScriptLanguage.VapourSynth));
        Assert.Contains(groups, g => g.Name == "std");
    }

    [Fact]
    public async Task BrowseAsync_NativePlugins_SortsGroupsAndFunctions()
    {
        var factory = Languages(VsNative(
            new VapourSynthFunction("std", "Crop", "clip:vnode", "clip:vnode;"),
            new VapourSynthFunction("std", "BlankClip", "", "clip:vnode;"),
            new VapourSynthFunction("resize", "Bilinear", "clip:vnode", "clip:vnode;")));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);

        Assert.Equal(["resize", "std"], groups.Select(group => group.Name));
        Assert.Equal(["BlankClip", "Crop"],
            Assert.Single(groups, group => group.Name == "std").Functions.Select(item => item.Name));
    }

    [Fact]
    public async Task BrowseAsync_ThisFile_SortsFirst()
    {
        const string text = "def Zoo():\n    pass\ndef Apple():\n    pass\n";
        var factory = Languages(VsNative(new VapourSynthFunction("std", "Crop", "clip:vnode", "clip:vnode;")));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        Assert.Equal("This file", groups[0].Name);
        Assert.Equal(["Apple", "Zoo"], groups[0].Functions.Select(item => item.Name));
    }

    [Fact]
    public async Task BrowseAsync_MixedCaseFunctions_SortsTogether()
    {
        const string text = "import vapoursynth as vs\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["havsfunc"] = "def YAHR():\n    pass\ndef aaf():\n    pass\ndef AverageFrames():\n    pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        Assert.Equal(["aaf", "AverageFrames", "YAHR"],
            Assert.Single(groups, group => group.Name == "havsfunc").Functions.Select(item => item.Name));
    }

    [Fact]
    public async Task BrowseAsync_AviSynthFunctions_SortsIgnoreCase()
    {
        var factory = Languages(avisynth: AvsNative(
            new AviSynthFilter("Crop", "c[left]i", "InternalFunctions"),
            new AviSynthFilter("BlankClip", "", "InternalFunctions"),
            new AviSynthFilter("zzSource", "s", "PluginFunctions"),
            new AviSynthFilter("FFVideoSource", "s", "PluginFunctions")));

        var groups = await factory.BrowseAsync(ScriptLanguage.AviSynth, "", CancellationToken.None);

        Assert.Equal(["Internal", "Plugin"], groups.Select(group => group.Name));
        Assert.Equal(BrowseGroupKind.Internal, Assert.Single(groups, group => group.Name == "Internal").Kind);
        Assert.Equal(BrowseGroupKind.Plugin, Assert.Single(groups, group => group.Name == "Plugin").Kind);
        Assert.Equal(["BlankClip", "Crop"],
            Assert.Single(groups, group => group.Name == "Internal").Functions.Select(item => item.Name));
        Assert.Equal(["FFVideoSource", "zzSource"],
            Assert.Single(groups, group => group.Name == "Plugin").Functions.Select(item => item.Name));
    }

    [Fact]
    public async Task BrowseAsync_ExtraPackage_LoadsUnimported()
    {
        const string text = "import vapoursynth as vs\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "def Foo():\n    return 1\n"
        }), packages: new FakePackageDirectory("helper"));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var helper = Assert.Single(groups, g => g.Name == "helper");
        Assert.Contains(helper.Functions, f => f.Name == "Foo");
    }

    [Fact]
    public async Task BrowseAsync_ImportedSubmodule_ListsNestedFunction()
    {
        const string text = "import pkg.sub\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["pkg"] = "",
            ["pkg.sub"] = "def Deep():\n    pass\n"
        }));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var pkg = Assert.Single(groups, g => g.Name == "pkg");
        var deep = Assert.Single(pkg.Functions, f => f.Name == "Deep");
        Assert.Equal("pkg.sub.Deep()", deep.InsertText);
    }

    [Fact]
    public async Task BrowseAsync_AviSynthImport_ListsImportedFunction()
    {
        const string text = "Import(\"helper.avsi\")\n";
        var factory = Languages(avisynthIncludes: Includes((_, _) =>
            new IncludeFile("/plugins/helper.avsi", "function Helper(clip c) { c }\n")));

        var groups = await factory.BrowseAsync(ScriptLanguage.AviSynth, text, CancellationToken.None);

        var local = Assert.Single(groups, g => g.Name == "This file");
        var helper = Assert.Single(local.Functions, f => f.Name == "Helper");
        Assert.Null(helper.Offset);
    }

    [Fact]
    public async Task BrowseAsync_AviSynthDuplicateOverloads_KeepsOneRow()
    {
        var factory = Languages(avisynth: AvsNative(
            new AviSynthFilter("Crop", "c[left]i", "InternalFunctions"),
            new AviSynthFilter("Crop", "c[left]i", "InternalFunctions"),
            new AviSynthFilter("Crop", "c[left]i", "InternalFunctions")));

        var groups = await factory.BrowseAsync(ScriptLanguage.AviSynth, "", CancellationToken.None);

        Assert.Single(Assert.Single(groups, g => g.Name == "Internal").Functions, f => f.Name == "Crop");
    }

    [Fact]
    public async Task BrowseAsync_ManyPackagesTwice_DoesNotReread()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < 100; i++)
        {
            var name = "pkg" + i;
            files[name] = "def F" + i + "():\n    pass\n";
        }
        var reads = 0;
        var factory = Languages(vapoursynthIncludes: Includes((specifier, _) =>
        {
            if (!files.TryGetValue(specifier, out var text))
            {
                return null;
            }

            Interlocked.Increment(ref reads);
            return new IncludeFile("/site/" + specifier + ".py", text);
        }), packages: new FakePackageDirectory([..files.Keys]));

        await factory.BrowseAsync(ScriptLanguage.VapourSynth, "import vapoursynth as vs\n",
            CancellationToken.None);
        var first = reads;
        await factory.BrowseAsync(ScriptLanguage.VapourSynth, "import vapoursynth as vs\n",
            CancellationToken.None);
        await factory.BrowseAsync(ScriptLanguage.VapourSynth, "import vapoursynth as vs\n",
            CancellationToken.None);

        Assert.Equal(100, first);
        Assert.Equal(first, reads);
    }

    [Fact]
    public async Task BrowseAsync_UnimportedPackage_ListsSubmoduleExports()
    {
        const string text = "import vapoursynth as vs\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["pkg"] = "from . import sub\n",
            [".sub"] = "def Deep():\n    pass\n"
        }), packages: new FakePackageDirectory("pkg"));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        var pkg = Assert.Single(groups, g => g.Name == "pkg");
        var deep = Assert.Single(pkg.Functions, f => f.Name == "Deep");
        Assert.Equal("pkg.sub.Deep()", deep.InsertText);
    }

    [Fact]
    public async Task BrowseAsync_FromImport_DoesNotListUnderThisFile()
    {
        const string text = "from helper import Filter\n";
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class Filter:\n    pass\n"
        }), packages: new FakePackageDirectory("helper"));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        Assert.DoesNotContain(groups, g => g.Name == "This file");
        var helper = Assert.Single(groups, g => g.Name == "helper");
        Assert.Contains(helper.Functions, f => f.Name == "Filter");
    }

    [Theory]
    [InlineData("helper = 1\n")]
    [InlineData("def helper(): pass\n")]
    [InlineData("import helper\nfrom other import helper\n")]
    public async Task BrowseAsync_OccupiedQualifier_OmitsInstalledPackage(string text)
    {
        var factory = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "def Foo():\n    pass\n",
            ["other"] = "def helper():\n    pass\n"
        }), packages: new FakePackageDirectory("helper"));

        var groups = await factory.BrowseAsync(ScriptLanguage.VapourSynth, text, CancellationToken.None);

        Assert.DoesNotContain(groups, g => g.Name == "helper");
    }
}
