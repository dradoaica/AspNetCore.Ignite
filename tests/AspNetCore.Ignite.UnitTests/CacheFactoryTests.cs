using Apache.Ignite.Core.Client;
using AspNetCore.Ignite.Options;
using System.Text;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class CacheFactoryTests
{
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
