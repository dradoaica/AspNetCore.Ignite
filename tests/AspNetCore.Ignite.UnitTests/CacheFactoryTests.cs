using Apache.Ignite.Core;
using Apache.Ignite.Core.Cache.Configuration;
using Apache.Ignite.Core.Client;
using Apache.Ignite.Core.Client.Cache;
using AspNetCore.Ignite.Options;
using System.Text;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class CacheFactoryTests
{
    /// <summary>
    ///     A directory name has at most 255 bytes, <c>cache-</c> or <c>cacheGroup-</c> included. In a group, the name
    ///     of the cache may be longer: such a cache works, and refusing it would cut applications off from its entries.
    /// </summary>
    public static readonly TheoryData<string, string?> LongestNames = new()
    {
        { new string('n', 249), null },
        { new string('n', 300), new string('g', 244) },
    };

    public static readonly TheoryData<string, string?> UnusableNames = new()
    {
        { new string('n', 250), null },
        { new string('ü', 125), null },
        { "n", new string('g', 245) },
        { "\U0001F600", null },
        { "\U0001F600", "g" },
        { "n", "\U0001F600" },
    };

    [Fact]
    public void CacheDefaults_PlatformCacheIsOptIn()
    {
        Assert.Null(CacheFactory.GetPlatformCacheConfiguration<int, string>(new IgniteCacheOptions()));

        var platformCache = CacheFactory.GetPlatformCacheConfiguration<int, string>(
            new IgniteCacheOptions
            {
                EnablePlatformCache = true,
            }
        );

        Assert.NotNull(platformCache);
        Assert.Equal("System.String", platformCache.ValueTypeName);
    }

    [Fact]
    public void CacheDefaults_GroupByValueType()
    {
        Assert.Equal("System.String", CacheFactory.GetGroupName<string>(new IgniteCacheOptions()));
        Assert.Null(
            CacheFactory.GetGroupName<string>(
                new IgniteCacheOptions
                {
                    GroupByValueType = false,
                }
            )
        );
    }

    /// <summary>Group names are durable: another one would put new caches of a type into another group.</summary>
    [Fact]
    public void AGroupNameTooLongForADirectory_IsShortened() => Assert.Equal(
        "Dictionary`2-8f3601d8878645cb82757da78a5b2644b07bc06f3eafe8dc54a92941638454c3",
        CacheFactory.GetGroupName<Dictionary<string, List<Dictionary<string, int>>>>(new IgniteCacheOptions())
    );

    [Fact]
    public void AGroupName_FitsADirectoryName_AlsoWhileASnapshotIsRestored()
    {
        // each level of an array adds 2 characters: up to the longest name that is kept
        var longest = typeof(string);
        while (longest.FullName!.Length < 255 - "_tmp_snp_restore_cacheGroup-".Length)
        {
            longest = longest.MakeArrayType();
        }

        Assert.Equal(longest.FullName, CacheFactory.GetGroupName(longest));
        var shortened = CacheFactory.GetGroupName(longest.MakeArrayType());

        Assert.StartsWith("String[]", shortened);
        Assert.InRange(Encoding.UTF8.GetByteCount(shortened), 1, longest.FullName.Length);
    }

    [Theory]
    [MemberData(nameof(LongestNames))]
    public void NamesThatFitADirectoryName_AreCreated(string cacheName, string? groupName)
    {
        string? created = null;
        var client = Fake.Of<IIgniteClient>((_, arguments) =>
            {
                created = ((CacheClientConfiguration)arguments[0]!).Name;
                return null;
            }
        );

        CacheFactory.GetOrCreateCacheClient<int, string>(client, cacheName, cache => cache.GroupName = groupName);

        Assert.Equal(cacheName, created);
    }

    [Theory]
    [MemberData(nameof(UnusableNames))]
    public void NamesThatDoNotWork_AreRefused_BeforeAnyServerSeesThem(string cacheName, string? groupName)
    {
        var client = Fake.Of<IIgniteClient>((member, _) => throw new NotSupportedException(member));
        var node = Fake.Of<IIgnite>((member, _) => throw new NotSupportedException(member));

        Assert.Throws<ArgumentException>(() =>
            CacheFactory.GetOrCreateCacheClient<int, string>(client, cacheName, cache => cache.GroupName = groupName)
        );
        Assert.Throws<ArgumentException>(() =>
            CacheFactory.GetOrCreateCache<int, string>(node, cacheName, cache => cache.GroupName = groupName)
        );
    }

    /// <summary>A read after a write returns the written value, unless the caller chooses otherwise.</summary>
    [Fact]
    public void Reads_AreFromThePrimaryCopy_UnlessTheCallerChangesIt()
    {
        List<bool> readFromBackup = [];
        var client = Fake.Of<IIgniteClient>((_, arguments) =>
            {
                readFromBackup.Add(((CacheClientConfiguration)arguments[0]!).ReadFromBackup);
                return null;
            }
        );
        var node = Fake.Of<IIgnite>((_, arguments) =>
            {
                readFromBackup.Add(((CacheConfiguration)arguments[0]!).ReadFromBackup);
                return null;
            }
        );

        CacheFactory.GetOrCreateCacheClient<int, string>(client, "c");
        CacheFactory.GetOrCreateCache<int, string>(node, "c");
        CacheFactory.GetOrCreateCacheClient<int, string>(client, "c", cache => cache.ReadFromBackup = true);
        CacheFactory.GetOrCreateCache<int, string>(node, "c", cache => cache.ReadFromBackup = true);

        Assert.Equal([false, false, true, true,], readFromBackup);
    }

    [Fact]
    public void GetOrCreateCacheClient_WithPlatformCache_IsRefused()
    {
        // a thin client cannot configure a platform cache: the setting must not be dropped silently
        var client = Fake.Of<IIgniteClient>((member, _) => throw new NotSupportedException(member));

        var exception = Assert.Throws<NotSupportedException>(() => CacheFactory.GetOrCreateCacheClient<int, string>(
                client,
                "c",
                cacheOptions: new IgniteCacheOptions
                {
                    EnablePlatformCache = true,
                }
            )
        );
        Assert.Contains("EnablePlatformCache", exception.Message, StringComparison.Ordinal);
    }
}
