using Apache.Ignite.Core.Client;
using AspNetCore.Ignite.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using System.Diagnostics;
using System.Net.Sockets;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class IgniteManagerTests
{
    public static TheoryData<Exception, bool> TransientCases => new()
    {
        {
            new SocketException(), true
        },
        {
            new IOException(), true
        },
        {
            new TimeoutException(), true
        },
        {
            new AggregateException(new SocketException(), new IOException()), true
        },
        {
            new IgniteClientException("x", new AggregateException(new SocketException()), ClientStatusCode.Fail), true
        },
        {
            new IgniteClientException("x", null, ClientStatusCode.InvalidNodeState), true
        },
        // the two answers of an inactive cluster (Ignite 2.18.0)
        {
            new IgniteClientException(
                "Can not perform the operation because the cluster is inactive. Note, that the cluster is considered ...",
                null,
                ClientStatusCode.Fail
            ),
            true
        },
        {
            new IgniteClientException(
                "Cannot perform cache operation because the cluster is inactive.",
                null,
                ClientStatusCode.Fail
            ),
            true
        },
        {
            new IgniteClientException("invalid cache configuration", null, ClientStatusCode.Fail), false
        },
        {
            new IgniteClientException("x", null, ClientStatusCode.AuthenticationFailed), false
        },
        {
            new IgniteClientException("x", null, ClientStatusCode.SecurityViolation), false
        },
        {
            new AggregateException(new SocketException(), new ArgumentException()), false
        },
        {
            new AggregateException(), false
        },
        {
            new InvalidOperationException(), false
        },
    };

    [Theory]
    [MemberData(nameof(TransientCases))]
    public void IsTransient_ClassifiesExceptions(Exception exception, bool expected) =>
        Assert.Equal(expected, IgniteManager.IsTransient(exception));

    [Theory]
    [InlineData(1, 2)]
    [InlineData(4, 16)]
    [InlineData(5, 30)]
    [InlineData(20, 30)]
    public void RetryDelay_GrowsExponentially_UpToThirtySeconds(int retryAttempt, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), IgniteManager.RetryDelay(retryAttempt));

    [Fact]
    public async Task ConcurrentCallers_ShareOneConnectionAttempt()
    {
        // nothing listens on port 1: each attempt fails fast, and no retries are configured
        FakeTimeProvider time = new();
        using IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                Endpoints = ["127.0.0.1:1",],
                ConnectRetryCount = 0,
                SocketTimeout = TimeSpan.FromSeconds(1),
            }
        )
        {
            Clock = time,
        };

        var attempts = Enumerable.Range(0, 10).Select(_ => igniteManager.GetClientAsync()).ToList();

        _ = Assert.Single(attempts.Distinct());
        await Assert.ThrowsAnyAsync<Exception>(() => attempts[0]);
        // not a new attempt at once, as every request of a busy application would start one
        time.Advance(TimeSpan.FromSeconds(1.9));
        Assert.Same(attempts[0], igniteManager.GetClientAsync());
        // a failed attempt is not kept longer: the next call starts a new one
        time.Advance(TimeSpan.FromSeconds(0.1));
        var nextAttempt = igniteManager.GetClientAsync();
        Assert.NotSame(attempts[0], nextAttempt);
        await Assert.ThrowsAnyAsync<Exception>(() => nextAttempt);
    }

    [Fact]
    public void OperationRetries_DoNotRetryAFailedConnection()
    {
        // nothing listens on port 1; the 3 operation retries would wait 2 + 4 + 8 s if they connected again
        using IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                Endpoints = ["127.0.0.1:1",],
                ConnectRetryCount = 0,
                OperationRetryCount = 3,
                SocketTimeout = TimeSpan.FromSeconds(1),
            }
        );
        var stopwatch = Stopwatch.StartNew();

        // the blocking member, obsolete until its removal in the next major version (docs/adrs/0020)
#pragma warning disable CS0618
        Assert.ThrowsAny<Exception>(() => igniteManager.GetOrCreateCacheClient<string, string>("c"));
#pragma warning restore CS0618

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task GetOrCreateCacheClientAsync_DoesNotRetryAFailedConnection()
    {
        using IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                Endpoints = ["127.0.0.1:1",],
                ConnectRetryCount = 0,
                OperationRetryCount = 3,
                SocketTimeout = TimeSpan.FromSeconds(1),
            }
        );
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<Exception>(() => igniteManager.GetOrCreateCacheClientAsync<string, string>("c"));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task DestroyCacheAsync_RetriesATransientFailure()
    {
        var calls = 0;
        var client = Fake.Of<IIgniteClient>((member, _) => member switch
            {
                nameof(IIgniteClient.DestroyCache) => ++calls == 1 ? throw new SocketException() : null,
                nameof(IDisposable.Dispose) => null,
                _ => throw new NotSupportedException(member),
            }
        );
        using IgniteManager igniteManager = new(new IgniteClientOptions())
        {
            Connect = _ => client,
        };

        await igniteManager.DestroyCacheAsync("c");

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Dispose_EndsTheConnectionRetries()
    {
        // the connection retries would take 2 + 4 + 8 + ... s (about 90 s); Dispose ends them
        IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                Endpoints = ["127.0.0.1:1",],
                ConnectRetryCount = 6,
                SocketTimeout = TimeSpan.FromSeconds(1),
            }
        );
        var attempt = igniteManager.GetClientAsync();
        await Task.Delay(200);
        var stopwatch = Stopwatch.StartNew();

        igniteManager.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => attempt);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task AConnectionThatSucceedsAfterDispose_IsClosed()
    {
        var closed = 0;
        var client = Fake.Of<IIgniteClient>((member, _) => member == nameof(IDisposable.Dispose)
            ? ++closed
            : throw new NotSupportedException(member)
        );
        using ManualResetEventSlim connecting = new();
        using ManualResetEventSlim answer = new();
        IgniteManager igniteManager = new(new IgniteClientOptions())
        {
            Connect = _ =>
            {
                connecting.Set();
                answer.Wait(TimeSpan.FromSeconds(10));
                return client;
            },
        };
        var attempt = igniteManager.GetClientAsync();
        Assert.True(connecting.Wait(TimeSpan.FromSeconds(10)));

        igniteManager.Dispose();
        answer.Set();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => attempt);
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task GetOrCreateCacheClientAsync_StopsWaitingWhenCancelled()
    {
        // the connection retries would take 2 + 4 + 8 + ... s; cancelling ends the wait, not the shared attempt
        using IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                Endpoints = ["127.0.0.1:1",],
                ConnectRetryCount = 6,
                SocketTimeout = TimeSpan.FromSeconds(1),
            }
        );
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(200));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            igniteManager.GetOrCreateCacheClientAsync<string, string>("c", cancellationToken: cancellation.Token)
        );

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task ConnectionRetries_AreLoggedBeforeTheyWait()
    {
        CollectingLogger logger = new();
        using IgniteManager igniteManager = new(new IgniteClientOptions(), logger)
        {
            Connect = _ => throw new IgniteClientException("x", new SocketException(111), ClientStatusCode.Fail),
        };
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(500));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => igniteManager.GetClientAsync(cancellation.Token));

        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.StartsWith("Could not connect to Ignite; trying again in 2 s (retries left: 6): ", message);
        Assert.EndsWith(new SocketException(111).Message, message);
    }

    [Theory]
    [InlineData(false, "client.pfx", null, false, true)]
    [InlineData(false, null, "secret", false, true)]
    [InlineData(false, null, null, true, true)]
    [InlineData(false, null, null, false, false)]
    [InlineData(true, "client.pfx", "secret", true, false)]
    public void SslOptionsWithoutUseSsl_AreWarnedAbout(
        bool useSsl,
        string? certificate,
        string? password,
        bool skipValidation,
        bool expected
    )
    {
        CollectingLogger logger = new();
        using IgniteManager igniteManager = new(
            new IgniteClientOptions
            {
                UseSsl = useSsl,
                SslCertificatePath = certificate,
                SslCertificatePassword = password,
                SslSkipServerCertificateValidation = skipValidation,
            },
            logger
        );

        Assert.Equal(
            expected,
            logger.Entries.Any(entry => entry.Message.Contains("connects without TLS", StringComparison.Ordinal))
        );
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RetryAsync_ThrowsTheLastFailure_OnceTheRetriesAreUsedUp()
    {
        var calls = 0;

        await Assert.ThrowsAsync<SocketException>(() => IgniteManager.RetryAsync<int>(
                2,
                () =>
                {
                    calls++;
                    throw new SocketException();
                },
                _ => TimeSpan.Zero,
                CancellationToken.None
            )
        );
        Assert.Equal(3, calls);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task RetryAsync_DoesNotRetryAFailureThatIsNotTransient(int retryCount)
    {
        var calls = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() => IgniteManager.RetryAsync<int>(
                retryCount,
                () =>
                {
                    calls++;
                    throw new InvalidOperationException();
                },
                _ => TimeSpan.Zero,
                CancellationToken.None
            )
        );
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task RetryAsync_RetriesTransientFailures_UpToTheRetryCount()
    {
        var calls = 0;
        List<int> waits = [];

        var result = await IgniteManager.RetryAsync(
            3,
            () => ++calls < 4 ? throw new TimeoutException() : calls,
            retry =>
            {
                waits.Add(retry);
                return TimeSpan.Zero;
            },
            CancellationToken.None
        );

        Assert.Equal(4, result);
        Assert.Equal([1, 2, 3,], waits);
    }

    [Fact]
    public async Task RetryAsync_StopsWaitingWhenCancelled()
    {
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(100));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => IgniteManager.RetryAsync<int>(
                3,
                () => throw new SocketException(),
                _ => TimeSpan.FromMinutes(1),
                cancellation.Token
            )
        );

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }
}
