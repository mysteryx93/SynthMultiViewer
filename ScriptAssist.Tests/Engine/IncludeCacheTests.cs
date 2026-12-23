using HanumanInstitute.ScriptAssist.AviSynth;
using Xunit;

namespace HanumanInstitute.ScriptAssist.Tests.Engine;

public class IncludeCacheTests
{
    [Fact]
    public void IncludeCache_ManySmallEntries_AreRetained()
    {
        var cache = new IncludeCache<AviSynthInclude>();
        for (var i = 0; i < 100; i++)
        {
            cache.SetEntry("/plugins/f" + i + ".py", new AviSynthInclude([], []), cache.Version);
        }

        Assert.True(cache.TryEntry("/plugins/f0.py", out _));
        Assert.True(cache.TryEntry("/plugins/f99.py", out _));
    }

    [Fact]
    public void IncludeCache_PinnedEntries_SurviveUnpinnedFlood()
    {
        var cache = new IncludeCache<AviSynthInclude>();
        PinDocuments(cache, 8);
        var huge = new AviSynthInclude([new Symbol("F", [new string('x', 1_200_000)])], []);
        for (var i = 0; i < 8; i++)
        {
            cache.SetEntry("/plugins/f" + i + ".py", huge, cache.Version);
        }

        Assert.True(cache.TryEntry("/plugins/d0.py", out _));
        Assert.True(cache.TryEntry("/plugins/d7.py", out _));
        Assert.False(cache.TryEntry("/plugins/f0.py", out _));
        Assert.True(cache.TryEntry("/plugins/f7.py", out _));
    }

    [Fact]
    public void IncludeCache_ReleasedWorkingSet_CanEvict()
    {
        var cache = new IncludeCache<AviSynthInclude>();
        PinDocuments(cache, 8);
        var huge = new AviSynthInclude([new Symbol("F", [new string('x', 1_200_000)])], []);
        cache.Release("/doc0.vpy");
        for (var i = 0; i < 8; i++)
        {
            cache.SetEntry("/plugins/g" + i + ".py", huge, cache.Version);
        }

        Assert.False(cache.TryEntry("/plugins/d0.py", out _));
        Assert.True(cache.TryEntry("/plugins/d1.py", out _));
    }

    [Fact]
    public void IncludeCache_UnpinnedBytes_EvictsLargeHelpers()
    {
        var cache = new IncludeCache<AviSynthInclude>();
        var huge = new AviSynthInclude([new Symbol("F", [new string('x', 1_200_000)])], []);
        for (var i = 0; i < 8; i++)
        {
            cache.SetEntry("/plugins/h" + i + ".py", huge, cache.Version);
        }

        Assert.False(cache.TryEntry("/plugins/h0.py", out _));
        Assert.True(cache.TryEntry("/plugins/h7.py", out _));
    }

    [Fact]
    public void IncludeCache_PinnedLargeHelpers_SurviveByteEviction()
    {
        var cache = new IncludeCache<AviSynthInclude>();
        var huge = new AviSynthInclude([new Symbol("F", [new string('x', 1_200_000)])], []);
        cache.Retain("/doc.vpy", new Dictionary<string, AviSynthInclude>(StringComparer.Ordinal)
        {
            ["/plugins/pinned.py"] = huge
        }, new Dictionary<(string Specifier, string? From), string?>(), cache.Version);
        for (var i = 0; i < 8; i++)
        {
            cache.SetEntry("/plugins/h" + i + ".py", huge, cache.Version);
        }

        Assert.True(cache.TryEntry("/plugins/pinned.py", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncludeCache_SharedPinRelease_EvictsOnlyAfterLastRelease(bool releaseBoth)
    {
        const string shared = "/plugins/shared.avsi";
        var cache = new IncludeCache<AviSynthInclude>(pathLimit: 1);
        var entry = new AviSynthInclude([new Symbol("F", [new string('x', 1_200_000)])], []);
        var entries = new Dictionary<string, AviSynthInclude> { [shared] = entry };
        var paths = new Dictionary<(string, string?), string?> { [("missing.avsi", shared)] = null };
        cache.Retain("/first.avs", entries, paths, cache.Version);
        cache.Retain("/second.avs", entries, paths, cache.Version);
        cache.Release("/first.avs");
        if (releaseBoth)
        {
            cache.Release("/second.avs");
        }

        cache.Retain("/third.avs", new Dictionary<string, AviSynthInclude>(), new Dictionary<(string, string?), string?>
        {
            [("other.avsi", shared)] = null
        }, cache.Version);

        Assert.Equal(!releaseBoth, cache.TryPath("missing.avsi", shared, out _));
    }

    [Fact]
    public void IncludeCache_ReplacedEntrySize_UsesNewByteCount()
    {
        const string replaced = "/plugins/replaced.avsi";
        var cache = new IncludeCache<AviSynthInclude>();
        var large = new AviSynthInclude([new Symbol("F", [new string('x', 1_200_000)])], []);
        cache.SetEntry(replaced, large, cache.Version);
        cache.SetEntry("/plugins/other.avsi", new([], []), cache.Version);
        cache.SetEntry(replaced, new([], []), cache.Version);

        cache.SetEntry("/plugins/new.avsi", large, cache.Version);

        Assert.True(cache.TryEntry(replaced, out _));
        Assert.True(cache.TryEntry("/plugins/other.avsi", out _));
    }

    private static void PinDocuments(IncludeCache<AviSynthInclude> cache, int count)
    {
        var version = cache.Version;
        var paths = new Dictionary<(string Specifier, string? From), string?>();
        for (var i = 0; i < count; i++)
        {
            var entries = new Dictionary<string, AviSynthInclude>(StringComparer.Ordinal)
            {
                ["/plugins/d" + i + ".py"] = new([], [])
            };
            cache.Retain("/doc" + i + ".vpy", entries, paths, version);
        }
    }
}
