using Apache.Ignite.Core;
using Apache.Ignite.Core.Communication.Tcp;
using Apache.Ignite.Core.Configuration;
using Apache.Ignite.Core.Deployment;
using Apache.Ignite.Core.Discovery.Tcp;
using Apache.Ignite.Core.Discovery.Tcp.Static;
using Apache.Ignite.Core.Events;
using Apache.Ignite.Core.Ssl;
using AspNetCore.IgniteServer.Utils;
using Serilog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml.Linq;

namespace AspNetCore.IgniteServer;

/// <summary>Creates the node configuration: the default one (or a -ConfigFile), adjusted by the settings.</summary>
internal static class IgniteConfigurationFactory
{
    /// <summary>
    ///     Lets the .NET host, not the JVM, handle SIGTERM/SIGINT (a JVM shutdown hook would stop the node behind the
    ///     host's back).
    /// </summary>
    internal const string ReduceSignalUsageJvmOption = "-Xrs";

    private const string ExitOnOutOfMemoryErrorFlag = "ExitOnOutOfMemoryError";

    private const int WalSegmentSize = 256 * 1024 * 1024;

    /// <summary>
    ///     Ignite's EVT_CONSISTENCY_VIOLATION, which Ignite.NET has no constant for.
    /// </summary>
    internal const int ConsistencyViolation = 135;

    /// <summary>
    ///     The events the server listens to: discovery (<c>DiscoveryEventListener</c>, <c>LostPartitionsListener</c>),
    ///     rebalancing (<c>RebalanceTracker</c>, <c>LostPartitionsListener</c>) and destroyed caches
    ///     (<c>RebalanceTracker</c>); and the one without which Ignite refuses <c>control.sh --consistency repair</c>
    ///     (docs/kubernetes.md). Ignite raises only the event types it includes, so these stay included when a
    ///     -ConfigFile sets includedEventTypes.
    /// </summary>
    internal static readonly IReadOnlyList<int> RequiredEventTypes =
    [
        EventType.NodeJoined, EventType.NodeLeft, EventType.NodeFailed, EventType.NodeSegmented,
        EventType.CacheRebalancePartDataLost, EventType.CacheRebalanceStarted, EventType.CacheRebalanceStopped,
        EventType.CacheStopped, ConsistencyViolation,
    ];

    /// <param name="settings">The server settings.</param>
    /// <param name="logger">Where the node logs.</param>
    /// <param name="getLocalIpAddress">
    ///     Resolves the address of this machine. It is called only when the node is its own static
    ///     discovery endpoint (USE_TCP_DISCOVERY_STATIC_IP_FINDER without CLUSTER_ENDPOINTS), so a failing DNS lookup does not
    ///     break nodes that do not need it.
    /// </param>
    /// <param name="springConfigPath">The rendered Spring configuration, if any.</param>
    public static IgniteConfiguration Create(
        IgniteServerSettings settings,
        ILogger logger,
        Func<string> getLocalIpAddress,
        string? springConfigPath = null
    )
    {
        var igniteConfiguration = CreateDefault();
        XElement? fileRegion = null;
        if (!string.IsNullOrWhiteSpace(settings.ConfigFile))
        {
            var xml = File.ReadAllText(settings.ConfigFile);
            ApplyConfigurationFile(igniteConfiguration, xml, logger);
            fileRegion = XElement.Parse(xml)
                .Descendants()
                .FirstOrDefault(element => element.Name.LocalName.Equals(
                        nameof(DataStorageConfiguration.DefaultDataRegionConfiguration),
                        StringComparison.OrdinalIgnoreCase
                    )
                );
            // Ignite.NET's connector has no SSL properties, and it replaces the one of the Spring configuration.
            if (settings.UseClientSsl && igniteConfiguration.ClientConnectorConfiguration != null)
            {
                throw new InvalidOperationException(
                    "USE_CLIENT_SSL cannot be used with a clientConnectorConfiguration in CONFIG_FILE (-ConfigFile): " +
                    "it would turn SSL off on the thin client port."
                );
            }

            // whatever event types the file includes (ApplyJvmOptions does the same for the JVM options)
            igniteConfiguration.IncludedEventTypes =
                [.. (igniteConfiguration.IncludedEventTypes ?? []).Union(RequiredEventTypes),];
        }

        if (!string.IsNullOrWhiteSpace(springConfigPath))
        {
            igniteConfiguration.SpringConfigUrl = springConfigPath;
        }

        ApplyJvmOptions(igniteConfiguration, settings);
        ApplyTimeoutsAndThreadPools(igniteConfiguration, settings);
        igniteConfiguration.MetricsExpireTime = TimeSpan.FromHours(settings.MetricsExpireTimeInHours);
        igniteConfiguration.MetricsLogFrequency = TimeSpan.FromMinutes(settings.MetricsLogFrequencyInMinutes);
        igniteConfiguration.MetricsUpdateFrequency = TimeSpan.FromSeconds(settings.MetricsUpdateFrequencyInSeconds);
        EnsureConsistentTimeouts(igniteConfiguration, logger);
        ApplyStorage(igniteConfiguration, settings, fileRegion, logger);
        ApplyDiscovery(igniteConfiguration, settings, getLocalIpAddress, logger);
        if (!string.IsNullOrWhiteSpace(settings.ConsistentId))
        {
            igniteConfiguration.ConsistentId = settings.ConsistentId;
        }

        if (settings.SqlSchemas.Count > 0)
        {
            igniteConfiguration.SqlSchemas = [.. settings.SqlSchemas,];
        }

        igniteConfiguration.SqlQueryHistorySize =
            settings.SqlQueryHistorySize ?? igniteConfiguration.SqlQueryHistorySize;
        // Loading .NET assemblies sent by other nodes runs their code on this node, so it is opt-in.
        igniteConfiguration.PeerAssemblyLoadingMode = settings.PeerAssemblyLoading
            ? PeerAssemblyLoadingMode.CurrentAppDomain : PeerAssemblyLoadingMode.Disabled;
        if (settings.EnableAuthentication)
        {
            igniteConfiguration.AuthenticationEnabled = true;
        }

        if (settings.UseSsl)
        {
            igniteConfiguration.SslContextFactory = new SslContextFactory
            {
                KeyStoreFilePath = settings.SslKeyStoreFilePath,
                // Ignite requires both passwords, so an unset one becomes an empty one.
                KeyStorePassword = settings.SslKeyStorePassword ?? string.Empty,
                TrustStoreFilePath = settings.SslTrustStoreFilePath,
                TrustStorePassword = settings.SslTrustStorePassword ?? string.Empty,
                KeyStoreType = settings.SslKeyStoreType,
                TrustStoreType = settings.SslTrustStoreType,
                KeyAlgorithm = settings.SslKeyAlgorithm,
                Protocol = settings.SslProtocol,
            };
        }

        igniteConfiguration.Logger = new SerilogIgniteLogger(logger);
        return igniteConfiguration;
    }

    public static IgniteConfiguration CreateDefault() => new()
    {
        AutoGenerateIgniteInstanceName = true,
        JvmOptions =
        [
            "-Djava.net.preferIPv4Stack=true", "-DIGNITE_QUIET=false", "-DIGNITE_WAL_MMAP=false",
            "-XX:MaxMetaspaceSize=256m", "-XX:ReservedCodeCacheSize=240m", "-XX:+AlwaysPreTouch",
            "-XX:+UseG1GC", "-XX:MaxGCPauseMillis=200", "-XX:+UseStringDeduplication",
            "-XX:+ParallelRefProcEnabled",
            "-XX:+DisableExplicitGC", "-XX:-OmitStackTraceInFastThrow",
            // As in the Ignite chart: a JVM that runs out of memory exits (and the pod restarts) instead of staying
            // half-dead in the process. It leaves a heap dump in /tmp.
            $"-XX:+{ExitOnOutOfMemoryErrorFlag}", "-XX:+HeapDumpOnOutOfMemoryError",
            "-XX:HeapDumpPath=/tmp/heapdump.hprof",
            .. ReadAddOpensJvmOptions(),
        ],
        DataStorageConfiguration = new DataStorageConfiguration
        {
            WalSegmentSize = WalSegmentSize,
        },
        WorkDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "work"),
        // Ignite.NET sends every timeout of an SPI it configures. Ignite then ignores FailureDetectionTimeout for that
        // SPI and logs "Failure detection timeout will be ignored". This applies here and to a TcpDiscoverySpi
        // configured from .NET (e.g., by -Cluster): the timeouts below are the ones in effect.
        CommunicationSpi = new TcpCommunicationSpi
        {
            MessageQueueLimit = 2048,
            SocketWriteTimeout = 5000,
            // How long a node keeps connecting to one that vanished; its reads and writes may wait meanwhile. Ignite's
            // defaults (10 attempts, each waiting longer, up to 10 minutes) stalled them for over 40 seconds.
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxConnectTimeout = TimeSpan.FromSeconds(5),
            ReconnectCount = 2,
        },
        // These apply to the discovery of the Spring configuration (Kubernetes), which .NET does not configure.
        FailureDetectionTimeout = TimeSpan.FromSeconds(30),
        ClientFailureDetectionTimeout = TimeSpan.FromSeconds(60),
        NetworkTimeout = TimeSpan.FromSeconds(10),
        IncludedEventTypes = [.. RequiredEventTypes,],
    };

    /// <summary>
    ///     Applies the properties the file sets (attributes and elements of its root) over
    ///     <paramref name="igniteConfiguration" />. The server's defaults (JVM options, timeouts, event types, ...) stay
    ///     unless the file overrides them. Nested configurations are replaced as a whole (e.g., a dataStorageConfiguration
    ///     element replaces the default one). <see cref="Create" /> then adds back the JVM options and event types the server
    ///     needs.
    /// </summary>
    internal static void ApplyConfigurationFile(IgniteConfiguration igniteConfiguration, string xml, ILogger logger)
    {
        var fileConfiguration = IgniteConfiguration.FromXml(xml);
        var root = XElement.Parse(xml);
        var names = root.Attributes()
            .Where(attribute => !attribute.IsNamespaceDeclaration)
            .Select(attribute => attribute.Name.LocalName)
            .Concat(root.Elements().Select(element => element.Name.LocalName))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var property = typeof(IgniteConfiguration).GetProperty(
                name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase
            );
            if (property is not { CanRead: true, CanWrite: true, })
            {
                continue;
            }

            if (property.Name == nameof(IgniteConfiguration.PeerAssemblyLoadingMode))
            {
                logger.Warning(
                    "The configuration file sets {Property}, but PEER_ASSEMBLY_LOADING decides it.",
                    property.Name
                );
                continue;
            }

            // The rendered Spring configuration takes its place (Create).
            if (property.Name == nameof(IgniteConfiguration.SpringConfigUrl))
            {
                logger.Warning(
                    "The configuration file sets {Property}, which the server's own Spring configuration replaces: " +
                    "put those beans in SPRING_EXTRA_BEANS_FILE and SPRING_EXTRA_PROPERTIES_FILE.",
                    property.Name
                );
                continue;
            }

            property.SetValue(igniteConfiguration, property.GetValue(fileConfiguration));
        }
    }

    /// <summary>Ignite refuses to start when clientFailureDetectionTimeout is less than metricsUpdateFrequency.</summary>
    internal static void EnsureConsistentTimeouts(IgniteConfiguration igniteConfiguration, ILogger logger)
    {
        if (igniteConfiguration.ClientFailureDetectionTimeout >= igniteConfiguration.MetricsUpdateFrequency)
        {
            return;
        }

        logger.Warning(
            "ClientFailureDetectionTimeout ({ClientFailureDetectionTimeout}) is raised to the metrics update " +
            "frequency ({MetricsUpdateFrequency}), as Ignite requires.",
            igniteConfiguration.ClientFailureDetectionTimeout,
            igniteConfiguration.MetricsUpdateFrequency
        );
        igniteConfiguration.ClientFailureDetectionTimeout = igniteConfiguration.MetricsUpdateFrequency;
    }

    private static void ApplyJvmOptions(IgniteConfiguration igniteConfiguration, IgniteServerSettings settings)
    {
        // The initial heap equals the maximum, as in the Ignite chart. With AlwaysPreTouch and guaranteed container
        // memory, the heap is allocated at the start and never grows at run time.
        igniteConfiguration.JvmInitialMemoryMb = settings.OnHeapMemory;
        igniteConfiguration.JvmMaxMemoryMb = settings.OnHeapMemory;
        List<string> jvmOptions = [.. igniteConfiguration.JvmOptions ?? [],];
        SetJvmOption(jvmOptions, "-XX:MaxMetaspaceSize=", settings.JvmMaxMetaspaceMb);
        SetJvmOption(jvmOptions, "-XX:ReservedCodeCacheSize=", settings.JvmReservedCodeCacheMb);
        SetJvmOption(jvmOptions, "-XX:MaxDirectMemorySize=", settings.JvmMaxDirectMemoryMb);
        SetJvmOption(jvmOptions, "-XX:G1HeapRegionSize=", settings.JvmG1HeapRegionMb);
        jvmOptions.AddRange(
            SplitJvmOptions(settings.ExtraJvmOpts) ??
            throw new InvalidOperationException("EXTRA_JVM_OPTS has an unclosed quote (see Validate).")
        );
        // The next three also when a -ConfigFile replaced the JVM options. A JVM without memory must exit, unless the
        // file or EXTRA_JVM_OPTS says otherwise (-XX:-ExitOnOutOfMemoryError).
        if (!jvmOptions.Any(option => option.EndsWith(ExitOnOutOfMemoryErrorFlag, StringComparison.Ordinal)))
        {
            jvmOptions.Add($"-XX:+{ExitOnOutOfMemoryErrorFlag}");
        }

        // without the add-opens, Ignite fails to start on Java 17
        foreach (var option in ReadAddOpensJvmOptions().Append(ReduceSignalUsageJvmOption))
        {
            if (!jvmOptions.Contains(option))
            {
                jvmOptions.Add(option);
            }
        }

        igniteConfiguration.JvmOptions = jvmOptions;
        if (!string.IsNullOrWhiteSpace(settings.ExtraClasspath))
        {
            var classpath = ExpandClasspath(settings.ExtraClasspath);
            igniteConfiguration.JvmClasspath = string.IsNullOrEmpty(igniteConfiguration.JvmClasspath) ? classpath
                : $"{igniteConfiguration.JvmClasspath}{Path.PathSeparator}{classpath}";
        }
    }

    /// <summary>
    ///     Splits options at whitespace, as a shell would: double or single quotes keep a value with spaces in one option
    ///     (<c>"-Dname=a b"</c> or <c>-Dname='a b'</c>), and are removed. Null when a quote is not closed.
    /// </summary>
    internal static List<string>? SplitJvmOptions(string? options)
    {
        List<string> split = [];
        if (string.IsNullOrWhiteSpace(options))
        {
            return split;
        }

        StringBuilder current = new();
        var inOption = false;
        char? quote = null;
        foreach (var c in options)
        {
            if (quote != null)
            {
                if (c == quote)
                {
                    quote = null;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
                inOption = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (inOption)
                {
                    split.Add(current.ToString());
                    current.Clear();
                    inOption = false;
                }
            }
            else
            {
                current.Append(c);
                inOption = true;
            }
        }

        if (quote != null)
        {
            return null;
        }

        if (inOption)
        {
            split.Add(current.ToString());
        }

        return split;
    }

    /// <summary>The JDK internals Ignite needs on Java 17, from config/jvm-add-opens.args (which control.sh reads too).</summary>
    private static IEnumerable<string> ReadAddOpensJvmOptions() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "config", "jvm-add-opens.args"))
            .Where(line => line.StartsWith("--", StringComparison.Ordinal));

    private static void SetJvmOption(List<string> jvmOptions, string prefix, int? megabytes)
    {
        if (megabytes is not { } value)
        {
            return;
        }

        jvmOptions.RemoveAll(option => option.StartsWith(prefix, StringComparison.Ordinal));
        jvmOptions.Add($"{prefix}{value}m");
    }

    /// <summary>The settings that are not set keep the value of the default configuration (or of -ConfigFile).</summary>
    private static void ApplyTimeoutsAndThreadPools(
        IgniteConfiguration igniteConfiguration,
        IgniteServerSettings settings
    )
    {
        igniteConfiguration.FailureDetectionTimeout = Milliseconds(settings.FailureDetectionTimeoutMs) ??
                                                      igniteConfiguration.FailureDetectionTimeout;
        igniteConfiguration.ClientFailureDetectionTimeout = Milliseconds(settings.ClientFailureDetectionTimeoutMs) ??
                                                            igniteConfiguration.ClientFailureDetectionTimeout;
        igniteConfiguration.NetworkTimeout =
            Milliseconds(settings.NetworkTimeoutMs) ?? igniteConfiguration.NetworkTimeout;
        igniteConfiguration.PublicThreadPoolSize =
            settings.PublicThreadPoolSize ?? igniteConfiguration.PublicThreadPoolSize;
        igniteConfiguration.SystemThreadPoolSize =
            settings.SystemThreadPoolSize ?? igniteConfiguration.SystemThreadPoolSize;
        igniteConfiguration.QueryThreadPoolSize =
            settings.QueryThreadPoolSize ?? igniteConfiguration.QueryThreadPoolSize;
        igniteConfiguration.ServiceThreadPoolSize =
            settings.ServiceThreadPoolSize ?? igniteConfiguration.ServiceThreadPoolSize;
        igniteConfiguration.StripedThreadPoolSize =
            settings.StripedThreadPoolSize ?? igniteConfiguration.StripedThreadPoolSize;
        igniteConfiguration.DataStreamerThreadPoolSize =
            settings.DataStreamerThreadPoolSize ?? igniteConfiguration.DataStreamerThreadPoolSize;
    }

    private static TimeSpan? Milliseconds(int? value) => value.HasValue ? TimeSpan.FromMilliseconds(value.Value) : null;

    /// <summary>
    ///     Entries separated by ':' or ';' (only ';' on Windows, where ':' follows the drive letter); a directory stands
    ///     for the *.jar files in it.
    /// </summary>
    internal static string ExpandClasspath(string classpath) => string.Join(
        Path.PathSeparator,
        classpath.Split(
                OperatingSystem.IsWindows() ? [';',] : [':', ';',],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
            .SelectMany<string, string>(entry => Directory.Exists(entry)
                ? Directory.GetFiles(entry, "*.jar").Order(StringComparer.Ordinal) : [entry,]
            )
    );

    /// <summary>The default data region (off-heap memory, persistence, page eviction), the data and WAL storage.</summary>
    private static void ApplyStorage(
        IgniteConfiguration igniteConfiguration,
        IgniteServerSettings settings,
        XElement? fileRegion,
        ILogger logger
    )
    {
        var region = GetDefaultDataRegion(igniteConfiguration);
        var (fileMaxSize, filePageEvictionMode) = (region.MaxSize, region.PageEvictionMode);
        region.MaxSize = (long)settings.OffHeapMemory * 1024 * 1024;
        region.MetricsEnabled = settings.EnableOffHeapMetrics;
        // Persistence is only ever turned on here, so a -ConfigFile that enables it keeps it. Authentication needs
        // it, because Ignite stores its users on disk.
        if (settings.PersistenceEnabled || settings.EnableAuthentication)
        {
            region.PersistenceEnabled = true;
        }

        // A persistent region evicts nothing (Ignite warns about the mode), but always has the mode that servers up to
        // 2.18 gave it: with any mode but Disabled, Ignite stores the cache id in each row on disk, and a node with the
        // other layout takes the stored data for corrupted.
        region.PageEvictionMode = !region.PersistenceEnabled && settings.PageEvictionMode is { } mode
            ? IgniteServerSettings.ParseValidEnum<DataPageEvictionMode>("PAGE_EVICTION_MODE", mode)
            : DataPageEvictionMode.Random2Lru;
        WarnIfReplaced(nameof(region.MaxSize), fileMaxSize, region.MaxSize, "DEFAULT_OFF_HEAP_MEMORY");
        if (!region.PersistenceEnabled)
        {
            WarnIfReplaced(
                nameof(region.PageEvictionMode),
                filePageEvictionMode,
                region.PageEvictionMode,
                "PAGE_EVICTION_MODE"
            );
        }

        var dataStorage = igniteConfiguration.DataStorageConfiguration;
        dataStorage.MetricsEnabled = settings.EnableOffHeapMetrics;
        dataStorage.StoragePath = NullIfBlank(settings.StoragePath) ?? dataStorage.StoragePath;
        dataStorage.WalPath = NullIfBlank(settings.WalPath) ?? dataStorage.WalPath;
        dataStorage.WalArchivePath = NullIfBlank(settings.WalArchivePath) ?? dataStorage.WalArchivePath;
        dataStorage.WalCompactionEnabled = settings.WalCompactionEnabled ?? dataStorage.WalCompactionEnabled;
        dataStorage.WalMode = settings.WalMode is { } walMode
            ? IgniteServerSettings.ParseValidEnum<WalMode>("WAL_MODE", walMode) : dataStorage.WalMode;
        return;

        // From the XML, because Ignite.NET fills in its defaults: a property that the file leaves out looks set too.
        void WarnIfReplaced<T>(string property, T fileValue, T value, string setting)
        {
            var isInFile = fileRegion != null &&
                           fileRegion.Attributes()
                               .Select(attribute => attribute.Name.LocalName)
                               .Concat(fileRegion.Elements().Select(element => element.Name.LocalName))
                               .Contains(property, StringComparer.OrdinalIgnoreCase);
            if (isInFile && !EqualityComparer<T>.Default.Equals(fileValue, value))
            {
                logger.Warning(
                    "The configuration file sets {Property}={FileValue} for the default data region, but {Setting:l} " +
                    "decides it: {Value}",
                    property,
                    fileValue,
                    setting,
                    value
                );
            }
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    ///     Whether a data region is persistent: the default one, or another one of a -ConfigFile. A cluster with any
    ///     persistent region starts inactive, records its baseline and keeps its data across restarts.
    /// </summary>
    internal static bool IsPersistent(IgniteConfiguration igniteConfiguration) =>
        igniteConfiguration.DataStorageConfiguration is { } dataStorage &&
        (dataStorage.DefaultDataRegionConfiguration?.PersistenceEnabled == true ||
         dataStorage.DataRegionConfigurations?.Any(region => region.PersistenceEnabled) == true);

    /// <summary>
    ///     Configures static discovery from .NET, unless <see cref="IgniteServerSettings.UsesKubernetesDiscovery" />. It
    ///     then replaces the discovery of the Spring configuration (Kubernetes).
    /// </summary>
    private static void ApplyDiscovery(
        IgniteConfiguration igniteConfiguration,
        IgniteServerSettings settings,
        Func<string> getLocalIpAddress,
        ILogger logger
    )
    {
        if (settings.UsesKubernetesDiscovery)
        {
            // Validate leaves this to the -ConfigFile, which may configure the discovery. If it does not, the node would
            // need the Kubernetes API without its settings, or fall back to multicast.
            if (!string.IsNullOrWhiteSpace(settings.ConfigFile) &&
                (igniteConfiguration.DiscoverySpi is TcpDiscoverySpi { IpFinder: null, } ||
                 (igniteConfiguration.DiscoverySpi is null &&
                  (string.IsNullOrWhiteSpace(settings.K8sNamespace) ||
                   string.IsNullOrWhiteSpace(settings.K8sServiceName)))))
            {
                throw new InvalidOperationException(
                    "CONFIG_FILE (-ConfigFile) configures no discovery with an ipFinder: add one, set " +
                    "CLUSTER_ENDPOINTS or USE_TCP_DISCOVERY_STATIC_IP_FINDER=true, or, without a discoverySpi in the " +
                    "file, set K8S_NAMESPACE and K8S_SERVICE_NAME."
                );
            }

            return;
        }

        if (igniteConfiguration.DiscoverySpi is not null and not TcpDiscoverySpi)
        {
            throw new InvalidOperationException(
                $"The discovery port and cluster endpoints need a TcpDiscoverySpi, the configuration uses " +
                $"{igniteConfiguration.DiscoverySpi.GetType().Name}."
            );
        }

        var discoverySpi = (TcpDiscoverySpi)(igniteConfiguration.DiscoverySpi ??= new TcpDiscoverySpi());
        discoverySpi.LocalPort = settings.SpiPort ?? discoverySpi.LocalPort;
        var endpoints = settings.ClusterEndpoints;
        if (endpoints.Count == 0 && settings.UseTcpDiscoveryStaticIpFinder)
        {
            // No other node is known, so the node is its own discovery endpoint, at the address and port it binds (a
            // -ConfigFile may set them). Other nodes join it by naming it in their CLUSTER_ENDPOINTS.
            var address = discoverySpi.LocalAddress ?? igniteConfiguration.Localhost;
            address = address is null or "" or "0.0.0.0" ? getLocalIpAddress() : address;
            endpoints = [$"{address}:{discoverySpi.LocalPort}",];
            if (discoverySpi.IpFinder != null)
            {
                logger.Warning(
                    "The configuration file sets an ipFinder, but this node uses its own address only: set " +
                    "USE_TCP_DISCOVERY_STATIC_IP_FINDER=false to use the file's, or CLUSTER_ENDPOINTS."
                );
            }

            if (!string.IsNullOrWhiteSpace(settings.K8sNamespace) ||
                !string.IsNullOrWhiteSpace(settings.K8sServiceName))
            {
                logger.Warning(
                    "K8S_NAMESPACE or K8S_SERVICE_NAME is set, but this node uses its own address only, as a cluster " +
                    "of its own: set USE_TCP_DISCOVERY_STATIC_IP_FINDER=false to find the other pods."
                );
            }
        }

        if (endpoints.Count > 0)
        {
            discoverySpi.IpFinder = new TcpDiscoveryStaticIpFinder
            {
                Endpoints = endpoints,
            };
        }
        else if (discoverySpi.IpFinder is null)
        {
            // only with a -ConfigFile: Validate refuses SPI_PORT without endpoints otherwise
            throw new InvalidOperationException(
                "SPI_PORT (-SpiPort) needs CLUSTER_ENDPOINTS, USE_TCP_DISCOVERY_STATIC_IP_FINDER=true, or an ipFinder in " +
                "the discoverySpi of CONFIG_FILE (-ConfigFile)."
            );
        }
    }

    private static DataRegionConfiguration GetDefaultDataRegion(IgniteConfiguration igniteConfiguration)
    {
        igniteConfiguration.DataStorageConfiguration ??= new DataStorageConfiguration
        {
            WalSegmentSize = WalSegmentSize,
        };
        return igniteConfiguration.DataStorageConfiguration.DefaultDataRegionConfiguration ??=
            new DataRegionConfiguration
            {
                Name = "default",
            };
    }
}
