using System.Diagnostics.CodeAnalysis;
using HanumanInstitute.ScriptAssist.AviSynth;
using HanumanInstitute.ScriptAssist.VapourSynth;
using Moq;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.Host;

using static AssistHarness;

[SuppressMessage("Usage", "xUnit1051:Calls to methods which accept CancellationToken should use TestContext.Current.CancellationToken")]
public class InsertionTests
{
    // Modules that scripts can import. Only helper is listed as an installed package.
    private static readonly Dictionary<string, string> Modules = new()
    {
        ["helper"] = "from helper import inner\ndef Foo(): pass\n",
        ["helper.inner"] = "def Deep(): pass\n",
        ["other"] = "def Foo(): pass\n"
    };

    private readonly ScriptLanguageFactory _factory = Languages(
        VsNative(new VapourSynthFunction("std", "Crop", "clip:vnode", "clip:vnode;")),
        AvsNative(new AviSynthFilter("Crop", "c[left]i", "InternalFunctions")),
        Includes(Read), packages: new FakePackageDirectory("helper"));

    // Any number of filler modules exist, so that a script can exceed the read limit.
    private static IncludeFile? Read(string specifier, string? _) =>
        Modules.TryGetValue(specifier, out var text) ? new($"/site/{specifier}.py", text) :
        specifier.StartsWith("filler", StringComparison.Ordinal) ? new($"/site/{specifier}.py", "x = 1\n") : null;

    // Imports as many modules as the binds can read, and one more.
    private static string ImportsPast(int binds) => string.Concat(Enumerable.Range(0, binds * ReadsPerBind + 1)
        .Select(i => $"import filler{i}\n"));

    private const int ReadsPerBind = IncludeCache<VapourSynthModuleParse>.ImportWorkLimit;

    [Theory]
    [InlineData("clip = ", "import helper\nclip = helper.Foo(|)")]
    [InlineData("import vapoursynth as vs\nclip = ", "import vapoursynth as vs\nimport helper\nclip = helper.Foo(|)")]
    [InlineData("from helper import Foo\nclip = ", "from helper import Foo\nimport helper\nclip = helper.Foo(|)")]
    [InlineData("import helper as h\nclip = ", "import helper as h\nimport helper\nclip = helper.Foo(|)")]
    [InlineData("def f():\n    import helper\nclip = ", "import helper\ndef f():\n    import helper\nclip = helper.Foo(|)")]
    [InlineData("\"\"\"\nimport helper\n\"\"\"\nclip = ", "\"\"\"\nimport helper\n\"\"\"\nimport helper\nclip = helper.Foo(|)")]
    [InlineData("import vapoursynth as vs\nx = 1\nimport os\nclip = ",
        "import vapoursynth as vs\nimport helper\nx = 1\nimport os\nclip = helper.Foo(|)")]
    [InlineData("import vapoursynth as vs\r\nclip = ", "import vapoursynth as vs\r\nimport helper\r\nclip = helper.Foo(|)")]
    [InlineData("#!/usr/bin/env python3\n# -*- coding: utf-8 -*-\n\"\"\"module docstring\"\"\"\nclip = ",
        "#!/usr/bin/env python3\n# -*- coding: utf-8 -*-\n\"\"\"module docstring\"\"\"\nimport helper\nclip = helper.Foo(|)")]
    [InlineData("from x import (\r\n    # exported functions\r\n    Foo,\r\n)\r\nclip = ",
        "from x import (\r\n    # exported functions\r\n    Foo,\r\n)\r\nimport helper\r\nclip = helper.Foo(|)")]
    [InlineData("from x import (\nclip = ", "import helper\nfrom x import (\nclip = helper.Foo(|)")]
    [InlineData("import os; x=1\nclip = ", "import os; x=1\nimport helper\nclip = helper.Foo(|)")]
    [InlineData("import os; x=(\n    1)\nclip = ", "import os; x=(\n    1)\nimport helper\nclip = helper.Foo(|)")]
    [InlineData("import os; x=\"\"\"\na\"\"\"; y=[\n1]\nclip = ", "import os; x=\"\"\"\na\"\"\"; y=[\n1]\nimport helper\nclip = helper.Foo(|)")]
    public async Task PlanInsertAsync_UnboundPackage_AddsImportAfterHeader(string script, string expected)
    {
        var function = await PackageFunction("Foo");

        var result = await Insert(function, script);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task PlanInsertAsync_UnterminatedHeader_StartsNewLine()
    {
        const string script = "import vapoursynth as vs";
        var function = await PackageFunction("Foo");

        var result = await Insert(function, script);

        Assert.Equal(script + Environment.NewLine + "import helper" + Environment.NewLine + "helper.Foo(|)", result);
    }

    [Theory]
    [InlineData("def f():\n    helper = 1\nclip = ")]
    [InlineData("def f():\n    unrelated = 1; helper = 2\nclip = ")]
    [InlineData("def f(): pass; helper = 1\nclip = ")]
    [InlineData("class Box:\n    helper = 1\nclip = ")]
    [InlineData("unrelated: helper = 1\nclip = ")]
    [InlineData("helper.attr = 1\nclip = ")]
    public async Task PlanInsertAsync_NameNotRebound_AddsImport(string script)
    {
        var function = await PackageFunction("Foo");

        var result = await Insert(function, script);

        Assert.Equal("import helper\n" + script + "helper.Foo(|)", result);
    }

    [Theory]
    [InlineData("import helper\nclip = ")]
    [InlineData("import os, helper\nclip = ")]
    [InlineData("import helper # note\nclip = ")]
    [InlineData("import helper as helper # note\nclip = ")]
    [InlineData("import helper.inner\nclip = ")]
    [InlineData("import helper.inner\nimport helper\nclip = ")]
    [InlineData("try:\n    import helper\nexcept ImportError:\n    import missing as helper\nclip = ")]
    public async Task PlanInsertAsync_ImportedPackage_InsertsOnlyCall(string script)
    {
        var function = await PackageFunction("Foo");

        var result = await Insert(function, script);

        Assert.Equal(script + "helper.Foo(|)", result);
    }

    [Theory]
    [InlineData("import helper\nhelper = 1\nclip = ")]
    [InlineData("import helper; helper = 1\nclip = ")]
    [InlineData("helper = 1\nclip = ")]
    [InlineData("helper: int = 1\nclip = ")]
    [InlineData("unrelated = helper = 1\nclip = ")]
    [InlineData("def helper(): pass\nclip = ")]
    [InlineData("class helper:\n    pass\nclip = ")]
    [InlineData("import helper\ndel helper\nclip = ")]
    [InlineData("import helper\nfor helper in items:\n    pass\nclip = ")]
    [InlineData("import helper\nhelper, x = 1, 2\nclip = ")]
    [InlineData("with manager() as helper:\n    pass\nclip = ")]
    [InlineData("with (\n    manager() as unused,\n    other() as helper,\n):\n    pass\nclip = ")]
    [InlineData("x = 1\nfrom missing import helper\nclip = ")]
    [InlineData("x = 1\nimport missing as helper\nclip = ")]
    [InlineData("def f(helper):\n    clip = ")]
    [InlineData("import other as helper\nclip = ")]
    public async Task PlanInsertAsync_ReboundPackageName_IsBlocked(string script)
    {
        var function = await PackageFunction("Foo");

        var result = await Insert(function, script);

        Assert.Null(result);
    }

    [Fact]
    public async Task PlanInsertAsync_NameReboundBelowCaret_AddsImport()
    {
        const string script = "clip = \nhelper = 1\n";
        var function = await PackageFunction("Foo");

        var result = await Insert(function, script, "clip = ".Length);

        Assert.Equal("import helper\nclip = helper.Foo(|)\nhelper = 1\n", result);
    }

    [Theory]
    [InlineData("\nimport vapoursynth as vs\n")]
    [InlineData("\nimport helper\n")]
    [InlineData("import helper\n")]
    public async Task PlanInsertAsync_CaretAboveImports_IsBlocked(string script)
    {
        var function = await PackageFunction("Foo");

        var result = await Insert(function, script, 0);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("import helper\nclip = ", "clip = helper.Foo(|)")]
    [InlineData("clip = ", "import helper\nclip = helper.Foo(|)")]
    public async Task PlanInsertAsync_ImportsPastReadLimit_PlansLikeRepeatedRequest(string end, string expected)
    {
        var imports = ImportsPast(1);
        var function = await PackageFunction("Foo");

        var first = await Insert(function, imports + end);
        var second = await Insert(function, imports + end);

        Assert.Equal(imports + (end == "clip = " ? "" : "import helper\n") + expected, first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task PlanInsertAsync_MissingAliasPastReadLimit_IsBlocked()
    {
        var imports = ImportsPast(1);
        var function = await AliasFunction();

        var result = await Insert(function, imports + "clip = ");

        Assert.Null(result);
    }

    [Fact]
    public async Task PlanInsertAsync_ImportsBeyondEveryAttempt_IsBlocked()
    {
        var imports = ImportsPast(LanguageService.InsertionBindLimit);
        var function = await PackageFunction("Foo");

        var result = await Insert(function, imports + "clip = ");

        Assert.Null(result);
    }

    [Theory]
    [InlineData("import helper as h\nclip = ", "import helper as h\nclip = h.Foo(|)")]
    [InlineData("x = 1\nimport helper as h\nclip = ", "x = 1\nimport helper as h\nclip = h.Foo(|)")]
    [InlineData("import helper as h\nh = ", "import helper as h\nh = h.Foo(|)")]
    [InlineData("import helper as h; import missing as h\nclip = ", null)]
    [InlineData("h = 1\nclip = ", null)]
    [InlineData("import helper as h\nh = 1\nclip = ", null)]
    [InlineData("import other as h\nclip = ", null)]
    [InlineData("import helper\nclip = ", null)]
    [InlineData("clip = ", null)]
    public async Task PlanInsertAsync_FunctionBrowsedThroughAlias_RequiresSameModule(string script, string? expected)
    {
        var function = await AliasFunction();

        var result = await Insert(function, script);

        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task PlanInsertAsync_NestedModuleFunction_ImportsRootPackage()
    {
        var function = await PackageFunction("Deep");

        var result = await Insert(function, "clip = ");

        Assert.Equal("import helper\nclip = helper.inner.Deep(|)", result);
    }

    [Theory]
    [InlineData("clip = ", "clip = core.std.Crop(|)")]
    [InlineData("def f(core):\n    clip = ", "def f(core):\n    clip = core.std.Crop(|)")]
    [InlineData("core = 1\nclip = ", null)]
    [InlineData("def core(): pass\nclip = ", null)]
    [InlineData("del core\nclip = ", null)]
    [InlineData("core = []\nclip = ", null)]
    [InlineData("class core: pass\nclip = ", null)]
    [InlineData("core = ", "core = core.std.Crop(|)")]
    public async Task PlanInsertAsync_NativeFunction_RequiresCore(string script, string? expected)
    {
        var groups = await _factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        var function = Assert.Single(Assert.Single(groups, group => group.Name == "std").Functions);

        var result = await Insert(function, script);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("def Local(): pass\nclip = ", "def Local(): pass\nclip = Local(|)")]
    [InlineData("def Local(): pass\nLocal = 1\nclip = ", null)]
    [InlineData("def Local(): pass\ndef f():\n    def Local(): pass\n    clip = ", null)]
    [InlineData("from helper import Foo as Local\nclip = ", null)]
    [InlineData("clip = ", null)]
    public async Task PlanInsertAsync_DocumentFunction_RequiresDeclaration(string script, string? expected)
    {
        var groups = await _factory.BrowseAsync(ScriptLanguage.VapourSynth, "def Local(): pass\n", CancellationToken.None);
        var function = Assert.Single(Assert.Single(groups, group => group.Kind == BrowseGroupKind.Local).Functions);

        var result = await Insert(function, script);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("def f():\n    ", "\ndef Local(): pass\n", true)]
    [InlineData("clip = ", "\ndef Local(): pass\n", false)]
    public async Task PlanInsertAsync_DocumentFunctionDeclaredBelow_RequiresFunctionBody(string before, string after, bool allowed)
    {
        var groups = await _factory.BrowseAsync(ScriptLanguage.VapourSynth, after, CancellationToken.None);
        var function = Assert.Single(Assert.Single(groups, group => group.Kind == BrowseGroupKind.Local).Functions);

        var result = await Insert(function, before + after, before.Length);

        Assert.Equal(allowed ? before + "Local(|)" + after : null, result);
    }

    [Fact]
    public async Task PlanInsertAsync_NativeFunctionRemovedByRefresh_IsBlocked()
    {
        IReadOnlyList<VapourSynthFunction> plugins = [new("std", "Crop", "clip:vnode", "clip:vnode;")];
        IReadOnlyList<AviSynthFilter> filters = [new("Crop", "c[left]i", "InternalFunctions")];
        var vapoursynth = new Mock<IVapourSynthNativeCatalog>();
        var avisynth = new Mock<IAviSynthNativeCatalog>();
        vapoursynth.Setup(x => x.Read()).Returns(() => plugins);
        avisynth.Setup(x => x.Read()).Returns(() => filters);
        var factory = Languages(vapoursynth.Object, avisynth.Object);
        var plugin = await Row(ScriptLanguage.VapourSynth);
        var filter = await Row(ScriptLanguage.AviSynth);
        plugins = [];
        filters = [];
        factory.Refresh();
        async Task<BrowseFunction> Row(ScriptLanguage language) =>
            Assert.Single(Assert.Single(await factory.BrowseAsync(language, "", CancellationToken.None)).Functions);

        var pluginPlan = await factory.PlanInsertAsync(ScriptLanguage.VapourSynth, plugin, "", 0, CancellationToken.None);
        var filterPlan = await factory.PlanInsertAsync(ScriptLanguage.AviSynth, filter, "", 0, CancellationToken.None);

        Assert.Null(pluginPlan);
        Assert.Null(filterPlan);
    }

    [Theory]
    [InlineData("Internal", "clip = ", "clip = Crop(|)")]
    [InlineData("This file", "function local(clip c) { c }\nclip = ", "function local(clip c) { c }\nclip = Local(|)")]
    [InlineData("This file", "clip = ", null)]
    [InlineData("Internal", "function crop(clip c) { c }\nclip = ", null)]
    public async Task PlanInsertAsync_AviSynthFunction_RequiresDeclaration(string group, string script, string? expected)
    {
        var groups = await _factory.BrowseAsync(ScriptLanguage.AviSynth, "function Local(clip c) { c }\n", CancellationToken.None);
        var function = Assert.Single(Assert.Single(groups, item => item.Name == group).Functions);

        var result = await Insert(function, script, language: ScriptLanguage.AviSynth);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("clip = obj.", "")]
    [InlineData("clip = hel", "")]
    [InlineData("clip = ", "per")]
    [InlineData("# disabled ", "")]
    [InlineData("clip = \"", "\"")]
    public async Task PlanInsertAsync_OtherExpressionOrLiteral_IsBlocked(string before, string after)
    {
        var classes = Languages(vapoursynthIncludes: FilesReader(new Dictionary<string, string>
        {
            ["helper"] = "class Foo:\n    pass\n"
        }), packages: new FakePackageDirectory("helper"));
        var groups = await classes.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        var type = Assert.Single(Assert.Single(groups, group => group.Name == "helper").Functions);

        var plan = await classes.PlanInsertAsync(ScriptLanguage.VapourSynth, type, before + after, before.Length, CancellationToken.None);

        Assert.Null(plan);
    }

    [Theory]
    [InlineData("clip = last.", "", true)]
    [InlineData("x = 1\nclip = x.", "", false)]
    [InlineData("function MyCrop(clip c) { c }\nclip = My", "", false)]
    [InlineData("# disabled ", "", false)]
    [InlineData("/* ", " */", false)]
    [InlineData("x = \"", "\"", false)]
    public async Task PlanInsertAsync_AviSynthContext_RequiresCallableExpression(string before, string after, bool allowed)
    {
        var groups = await _factory.BrowseAsync(ScriptLanguage.AviSynth, "", CancellationToken.None);
        var function = Assert.Single(Assert.Single(groups).Functions);

        var result = await Insert(function, before + after, before.Length, ScriptLanguage.AviSynth);

        Assert.Equal(allowed ? before + "Crop(|)" + after : null, result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlanInsertAsync_CatalogReplacedWhilePlanning_CancelsPlan(bool refresh)
    {
        using var started = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var function = await PackageFunction("Foo");
        var factory = Languages(vapoursynthIncludes: Includes(ReadHeld));
        var plan = factory.PlanInsertAsync(ScriptLanguage.VapourSynth, function, "", 0, CancellationToken.None);
        IncludeFile? ReadHeld(string specifier, string? from)
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return Read(specifier, from);
        }

        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
            Replace(factory, refresh);
        }
        finally
        {
            release.Set();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => plan.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlanInsertAsync_CatalogReplacedAfterwards_InvalidatesPlan(bool refresh)
    {
        var function = await PackageFunction("Foo");
        var plan = await _factory.PlanInsertAsync(ScriptLanguage.VapourSynth, function, "", 0, CancellationToken.None);
        var before = plan!.Invalidated.IsCancellationRequested;

        Replace(_factory, refresh);

        Assert.False(before);
        Assert.True(plan.Invalidated.IsCancellationRequested);
    }

    private static void Replace(ScriptLanguageFactory factory, bool refresh)
    {
        if (refresh)
        {
            factory.Refresh();
        }
        else
        {
            factory.Configure(ScriptLanguage.VapourSynth, "other");
        }
    }

    // Lists a function of the installed package from a document that does not import it.
    private async Task<BrowseFunction> PackageFunction(string name)
    {
        var groups = await _factory.BrowseAsync(ScriptLanguage.VapourSynth, "", CancellationToken.None);
        return Assert.Single(Assert.Single(groups, group => group.Name == "helper").Functions, row => row.Name == name);
    }

    // Lists the same function from a document that imports the package under another name.
    private async Task<BrowseFunction> AliasFunction()
    {
        var groups = await _factory.BrowseAsync(ScriptLanguage.VapourSynth, "import helper as h\n", CancellationToken.None);
        return Assert.Single(Assert.Single(groups, group => group.Name == "h").Functions, row => row.Name == "Foo");
    }

    // Applies the plan and marks its caret, or returns null when the insertion is blocked.
    private async Task<string?> Insert(BrowseFunction function, string script, int? caret = null,
        ScriptLanguage language = ScriptLanguage.VapourSynth)
    {
        var plan = await _factory.PlanInsertAsync(language, function, script, caret ?? script.Length, CancellationToken.None);
        return plan?.Edits.Reverse().Aggregate(script, (text, edit) => text.Insert(edit.Offset, edit.Text))
            .Insert(plan.Caret, "|");
    }
}
