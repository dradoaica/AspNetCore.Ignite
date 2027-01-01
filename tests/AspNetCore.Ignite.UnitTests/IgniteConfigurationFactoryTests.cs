using Apache.Ignite.Core;
using Apache.Ignite.Core.Communication.Tcp;
using Apache.Ignite.Core.Configuration;
using Apache.Ignite.Core.Deployment;
using Apache.Ignite.Core.Discovery.Tcp;
using Apache.Ignite.Core.Discovery.Tcp.Static;
using Apache.Ignite.Core.Events;
using Apache.Ignite.Core.Ssl;
using AspNetCore.IgniteServer;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using System.Reflection;
using Xunit;

namespace AspNetCore.Ignite.UnitTests;

public sealed class IgniteConfigurationFactoryTests
{
    private static readonly string ConfigDirectory = Path.Combine(AppContext.BaseDirectory, "config");

    [Theory]
    [InlineData("default-config.xml", false)]
    [InlineData("persistent-config.xml", true)]
    public void ShippedConfigurationFiles_KeepTheServerDefaults(string file, bool persistent)
    {
        var configuration = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                EnableAuthentication = false,
                ConfigFile = Path.Combine(ConfigDirectory, file),
            },
            Logger.None,
            LocalAddress.Resolve
        );

        Assert.Contains(
            configuration.JvmOptions,
            option => option.StartsWith("--add-opens=", StringComparison.Ordinal)
        );
        Assert.Contains("-XX:MaxMetaspaceSize=256m", configuration.JvmOptions);
        Assert.Contains(EventType.CacheRebalancePartDataLost, configuration.IncludedEventTypes);
        // control.sh --consistency repair is refused without it
        Assert.Contains(IgniteConfigurationFactory.ConsistencyViolation, configuration.IncludedEventTypes);
        Assert.Equal(TimeSpan.FromSeconds(30), configuration.FailureDetectionTimeout);
        // Ignite refuses to start otherwise (the bug of -ConfigFile)
        Assert.True(configuration.ClientFailureDetectionTimeout >= configuration.MetricsUpdateFrequency);
        Assert.Equal(
            persistent,
            configuration.DataStorageConfiguration?.DefaultDataRegionConfiguration?.PersistenceEnabled == true
        );
    }

    [Fact]
    public void DefaultConfiguration_GivesUpSoonOnANodeThatVanished()
    {
        var communication = Assert.IsType<TcpCommunicationSpi>(
            IgniteConfigurationFactory.CreateDefault().CommunicationSpi
        );

        Assert.True(communication.MaxConnectTimeout * communication.ReconnectCount <= TimeSpan.FromSeconds(10));
        Assert.True(communication.ConnectTimeout <= communication.MaxConnectTimeout);
    }

    [Fact]
    public void ConfigurationFile_OverridesOnlyWhatItSets()
    {
        var configuration = IgniteConfigurationFactory.CreateDefault();
        CollectingSink sink = new();
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        IgniteConfigurationFactory.ApplyConfigurationFile(
            configuration,
            "<igniteConfiguration networkTimeout='00:00:42' peerAssemblyLoadingMode='CurrentAppDomain'><jvmOptions><string>-Dx=1</string></jvmOptions></igniteConfiguration>",
            logger
        );

        Assert.Equal(TimeSpan.FromSeconds(42), configuration.NetworkTimeout);
        Assert.Equal(["-Dx=1",], configuration.JvmOptions);
        Assert.Equal(TimeSpan.FromSeconds(30), configuration.FailureDetectionTimeout);
        Assert.Equal(PeerAssemblyLoadingMode.Disabled, configuration.PeerAssemblyLoadingMode);
        Assert.Contains(
            sink.Events,
            logEvent => logEvent.Level == LogEventLevel.Warning &&
                        logEvent.RenderMessage().Contains("PEER_ASSEMBLY_LOADING")
        );
    }

    [Fact]
    public void ConfigurationFile_SpringConfigUrl_IsReplacedWithAWarning()
    {
        var configuration = IgniteConfigurationFactory.CreateDefault();
        CollectingSink sink = new();
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        IgniteConfigurationFactory.ApplyConfigurationFile(
            configuration,
            "<igniteConfiguration springConfigUrl='beans.xml'/>",
            logger
        );

        Assert.Null(configuration.SpringConfigUrl);
        Assert.Contains(
            sink.Events,
            logEvent => logEvent.Level == LogEventLevel.Warning &&
                        logEvent.RenderMessage().Contains("SPRING_EXTRA_BEANS_FILE")
        );
    }

    [Theory]
    [InlineData(true, "<igniteConfiguration><clientConnectorConfiguration port='10900'/></igniteConfiguration>", true)]
    [InlineData(
        false,
        "<igniteConfiguration><clientConnectorConfiguration port='10900'/></igniteConfiguration>",
        false
    )]
    [InlineData(true, "<igniteConfiguration/>", false)]
    public void ConfigurationFile_WithAClientConnector_IsRefusedWithClientSsl(
        bool useClientSsl,
        string xml,
        bool refused
    )
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, xml);

            var ex = Record.Exception(() => IgniteConfigurationFactory.Create(
                    new IgniteServerSettings
                    {
                        EnableAuthentication = false,
                        UseClientSsl = useClientSsl,
                        ConfigFile = file,
                    },
                    Logger.None,
                    LocalAddress.Resolve
                )
            );

            // Ignite.NET's connector would replace the one with SSL
            Assert.Equal(refused, ex is InvalidOperationException && ex.Message.Contains("USE_CLIENT_SSL"));
            Assert.Equal(refused, ex != null);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("<igniteConfiguration/>", false)]
    [InlineData(
        "<igniteConfiguration><dataStorageConfiguration><defaultDataRegionConfiguration name='default' persistenceEnabled='true'/></dataStorageConfiguration></igniteConfiguration>",
        true
    )]
    // the default region in memory, another one persistent: still a persistent cluster
    [InlineData(
        "<igniteConfiguration><dataStorageConfiguration><defaultDataRegionConfiguration name='default'/><dataRegionConfigurations><dataRegionConfiguration name='durable' persistenceEnabled='true'/></dataRegionConfigurations></dataStorageConfiguration></igniteConfiguration>",
        true
    )]
    [InlineData(
        "<igniteConfiguration><dataStorageConfiguration><dataRegionConfigurations><dataRegionConfiguration name='cache'/></dataRegionConfigurations></dataStorageConfiguration></igniteConfiguration>",
        false
    )]
    public void Persistent_WhenAnyDataRegionIsPersistent(string xml, bool persistent)
    {
        var configuration = IgniteConfigurationFactory.CreateDefault();

        IgniteConfigurationFactory.ApplyConfigurationFile(configuration, xml, Logger.None);

        Assert.Equal(persistent, IgniteConfigurationFactory.IsPersistent(configuration));
    }

    /// <summary>
    ///     ApplyConfigurationFile copies the properties whose names the file's XML uses. This fails when Ignite.NET's XML
    ///     names and property names ever differ, which would make a -ConfigFile setting be skipped without a word.
    /// </summary>
    [Fact]
    public void ConfigurationFile_AppliesEveryScalarPropertyThatIgniteWritesToXml()
    {
        IgniteConfiguration source = new();
        List<PropertyInfo> properties = [];
        foreach (var property in typeof(IgniteConfiguration).GetProperties())
        {
            if (property is not { CanRead: true, CanWrite: true, } ||
                property.GetCustomAttribute<ObsoleteAttribute>() != null ||
                property.Name is nameof(IgniteConfiguration.PeerAssemblyLoadingMode)
                    or nameof(IgniteConfiguration.SpringConfigUrl) ||
                NonDefaultValue(property.PropertyType) is not { } value)
            {
                continue;
            }

            property.SetValue(source, value);
            properties.Add(property);
        }

        var configuration = IgniteConfigurationFactory.CreateDefault();
        IgniteConfigurationFactory.ApplyConfigurationFile(configuration, source.ToXml(), Logger.None);

        Assert.True(properties.Count > 30, $"only {properties.Count} properties were checked");
        Assert.All(
            properties,
            property => Assert.True(
                Equals(property.GetValue(source), property.GetValue(configuration)),
                $"{property.Name} was not applied from the XML"
            )
        );
    }

    private static object? NonDefaultValue(Type type) => (Nullable.GetUnderlyingType(type) ?? type) switch
    {
        var t when t == typeof(bool) => true,
        var t when t == typeof(int) => 4242,
        var t when t == typeof(long) => 4242L,
        var t when t == typeof(TimeSpan) => TimeSpan.FromSeconds(4242),
        var t when t == typeof(string) => "value-4242",
        _ => null,
    };

    [Fact]
    public void ConfigurationFile_KeepsTheJvmOptionsAndEventTypesTheServerNeeds()
    {
        var file = Path.GetTempFileName();
        try
        {
            // a file that replaces both lists
            File.WriteAllText(
                file,
                $"<igniteConfiguration><jvmOptions><string>-Dx=1</string></jvmOptions><includedEventTypes><int>{EventType.CacheObjectPut}</int></includedEventTypes></igniteConfiguration>"
            );

            var configuration = IgniteConfigurationFactory.Create(
                new IgniteServerSettings
                {
                    EnableAuthentication = false,
                    ConfigFile = file,
                },
                Logger.None,
                LocalAddress.Resolve
            );

            Assert.Contains("-Dx=1", configuration.JvmOptions);
            // without the add-opens, Ignite fails to start on Java 17
            Assert.All(
                File.ReadLines(Path.Combine(ConfigDirectory, "jvm-add-opens.args"))
                    .Where(line => line.StartsWith("--", StringComparison.Ordinal)),
                option => Assert.Contains(option, configuration.JvmOptions)
            );
            Assert.Contains(IgniteConfigurationFactory.ReduceSignalUsageJvmOption, configuration.JvmOptions);
            Assert.Contains("-XX:+ExitOnOutOfMemoryError", configuration.JvmOptions);
            Assert.Contains(EventType.CacheObjectPut, configuration.IncludedEventTypes);
            // without these, readiness stops waiting for rebalancing and lost partitions are never reset
            Assert.All(
                IgniteConfigurationFactory.RequiredEventTypes,
                eventType => Assert.Contains(eventType, configuration.IncludedEventTypes)
            );
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void EnsureConsistentTimeouts_RaisesTheClientFailureDetectionTimeout()
    {
        IgniteConfiguration configuration = new()
        {
            MetricsUpdateFrequency = TimeSpan.FromSeconds(60),
            ClientFailureDetectionTimeout = TimeSpan.FromSeconds(30),
        };

        IgniteConfigurationFactory.EnsureConsistentTimeouts(configuration, Logger.None);

        Assert.Equal(TimeSpan.FromSeconds(60), configuration.ClientFailureDetectionTimeout);
    }

    [Fact]
    public void Options_SetJvmOptionsTimeoutsPoolsAndStorage()
    {
        var configuration = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                JvmMaxMetaspaceMb = 512,
                JvmMaxDirectMemoryMb = 2960,
                JvmReservedCodeCacheMb = 300,
                JvmG1HeapRegionMb = 8,
                ExtraJvmOpts = "-Dfoo=bar -Xrs",
                ExtraClasspath = "/extra/module.jar",
                FailureDetectionTimeoutMs = 7000,
                ClientFailureDetectionTimeoutMs = 45000,
                NetworkTimeoutMs = 5000,
                MetricsExpireTimeInHours = 12,
                MetricsLogFrequencyInMinutes = 3,
                MetricsUpdateFrequencyInSeconds = 30,
                EnableOffHeapMetrics = false,
                PublicThreadPoolSize = 11,
                SystemThreadPoolSize = 12,
                QueryThreadPoolSize = 13,
                ServiceThreadPoolSize = 14,
                StripedThreadPoolSize = 15,
                DataStreamerThreadPoolSize = 16,
                StoragePath = "/storage",
                WalPath = "/wal",
                WalArchivePath = "/wal/archive",
                WalCompactionEnabled = true,
                WalMode = "LOG_ONLY",
            },
            Logger.None,
            LocalAddress.Resolve
        );

        Assert.Contains("-XX:MaxMetaspaceSize=512m", configuration.JvmOptions);
        Assert.DoesNotContain("-XX:MaxMetaspaceSize=256m", configuration.JvmOptions);
        Assert.Contains("-XX:MaxDirectMemorySize=2960m", configuration.JvmOptions);
        Assert.Contains("-XX:ReservedCodeCacheSize=300m", configuration.JvmOptions);
        Assert.Contains("-XX:G1HeapRegionSize=8m", configuration.JvmOptions);
        Assert.Contains("-Dfoo=bar", configuration.JvmOptions);
        Assert.EndsWith("/extra/module.jar", configuration.JvmClasspath, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromSeconds(7), configuration.FailureDetectionTimeout);
        Assert.Equal(TimeSpan.FromSeconds(45), configuration.ClientFailureDetectionTimeout);
        Assert.Equal(TimeSpan.FromHours(12), configuration.MetricsExpireTime);
        Assert.Equal(TimeSpan.FromMinutes(3), configuration.MetricsLogFrequency);
        Assert.Equal(TimeSpan.FromSeconds(30), configuration.MetricsUpdateFrequency);
        Assert.Single(configuration.JvmOptions, option => option == "-Xrs");
        Assert.Equal(TimeSpan.FromSeconds(5), configuration.NetworkTimeout);
        Assert.Equal(11, configuration.PublicThreadPoolSize);
        Assert.Equal(12, configuration.SystemThreadPoolSize);
        Assert.Equal(13, configuration.QueryThreadPoolSize);
        Assert.Equal(14, configuration.ServiceThreadPoolSize);
        Assert.Equal(15, configuration.StripedThreadPoolSize);
        Assert.Equal(16, configuration.DataStreamerThreadPoolSize);
        var dataStorage = configuration.DataStorageConfiguration;
        Assert.Equal("/storage", dataStorage.StoragePath);
        Assert.Equal("/wal", dataStorage.WalPath);
        Assert.Equal("/wal/archive", dataStorage.WalArchivePath);
        Assert.True(dataStorage.WalCompactionEnabled);
        Assert.Equal(WalMode.LogOnly, dataStorage.WalMode);
        Assert.False(dataStorage.MetricsEnabled);
        Assert.False(dataStorage.DefaultDataRegionConfiguration.MetricsEnabled);
    }

    [Theory]
    [InlineData("ns", null, true, true)]
    [InlineData(null, "ignite", true, true)]
    [InlineData(null, null, true, false)]
    // Kubernetes discovery, which uses them
    [InlineData("ns", "ignite", false, false)]
    public void KubernetesSettings_ThatTheStaticDiscoveryIgnores_AreWarnedAbout(
        string? k8sNamespace,
        string? k8sServiceName,
        bool staticIpFinder,
        bool expected
    )
    {
        CollectingSink logs = new();
        using var logger = logs.CreateLogger();

        IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                K8sNamespace = k8sNamespace,
                K8sServiceName = k8sServiceName,
                UseTcpDiscoveryStaticIpFinder = staticIpFinder,
            },
            logger,
            LocalAddress.Resolve
        );

        Assert.Equal(expected, logs.Logged("K8S_NAMESPACE or K8S_SERVICE_NAME is set"));
    }

    /// <summary>The sample stores of the other tests have the same password and type, so they do not see a mix-up.</summary>
    [Fact]
    public void SslSettings_EachReachTheirOwnProperty_OfTheNodeAndOfTheClientConnector()
    {
        IgniteServerSettings settings = new()
        {
            UseSsl = true,
            UseClientSsl = true,
            SslKeyStoreFilePath = "key-file",
            SslKeyStorePassword = "key-password",
            SslKeyStoreType = "key-type",
            SslTrustStoreFilePath = "trust-file",
            SslTrustStorePassword = "trust-password",
            SslTrustStoreType = "trust-type",
            SslKeyAlgorithm = "algorithm",
            SslProtocol = "protocol",
        };

        var ssl = Assert.IsType<SslContextFactory>(
            IgniteConfigurationFactory.Create(settings, Logger.None, LocalAddress.Resolve).SslContextFactory
        );
        Assert.Equal(
            ("key-file", "key-password", "key-type", "trust-file", "trust-password", "trust-type"),
            (ssl.KeyStoreFilePath, ssl.KeyStorePassword, ssl.KeyStoreType, ssl.TrustStoreFilePath,
                ssl.TrustStorePassword, ssl.TrustStoreType)
        );
        Assert.Equal(("algorithm", "protocol"), (ssl.KeyAlgorithm, ssl.Protocol));

        var connector = string.Concat(settings.ToSpringConfigXmlPlaceholders().Values);
        foreach (var (name, value) in new[]
                 {
                     ("keyStoreFilePath", "key-file"), ("keyStorePassword", "key-password"),
                     ("keyStoreType", "key-type"), ("trustStoreFilePath", "trust-file"),
                     ("trustStorePassword", "trust-password"), ("trustStoreType", "trust-type"),
                     ("keyAlgorithm", "algorithm"), ("protocol", "protocol"),
                 })
        {
            Assert.Contains($"<property name=\"{name}\" value=\"{value}\"/>", connector, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ExpandClasspath_ListsTheJarsOfDirectories()
    {
        var directory = Directory.CreateTempSubdirectory("extra-classpath");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "b.jar"), "");
            File.WriteAllText(Path.Combine(directory.FullName, "a.jar"), "");
            File.WriteAllText(Path.Combine(directory.FullName, "readme.txt"), "");

            var classpath = IgniteConfigurationFactory.ExpandClasspath($"{directory.FullName}:/opt/x.jar");

            Assert.Equal(
                string.Join(
                    Path.PathSeparator,
                    Path.Combine(directory.FullName, "a.jar"),
                    Path.Combine(directory.FullName, "b.jar"),
                    "/opt/x.jar"
                ),
                classpath
            );
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void SqlQueryHistorySize_IsZeroByDefault_AndIgnitesDefaultWhenUnset()
    {
        Assert.Equal(
            0,
            IgniteConfigurationFactory.Create(new IgniteServerSettings(), Logger.None, LocalAddress.Resolve)
                .SqlQueryHistorySize
        );
        Assert.Equal(
            IgniteConfiguration.DefaultSqlQueryHistorySize,
            IgniteConfigurationFactory.Create(
                    new IgniteServerSettings
                    {
                        SqlQueryHistorySize = null,
                    },
                    Logger.None,
                    LocalAddress.Resolve
                )
                .SqlQueryHistorySize
        );
    }

    [Fact]
    public void DefaultConfiguration_LogsSegmentation() => Assert.Contains(
        EventType.NodeSegmented,
        IgniteConfigurationFactory.CreateDefault().IncludedEventTypes
    );

    [Fact]
    public void Authentication_EnablesPersistence()
    {
        var configuration = IgniteConfigurationFactory.Create(
            new IgniteServerSettings(),
            Logger.None,
            LocalAddress.Resolve
        );

        Assert.True(configuration.AuthenticationEnabled);
        Assert.True(configuration.DataStorageConfiguration.DefaultDataRegionConfiguration.PersistenceEnabled);
    }

    [Fact]
    public void Memory_ConfiguresTheDefaultRegionAndTheJvm()
    {
        var configuration = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                EnableAuthentication = false,
                OffHeapMemory = 4096,
                OnHeapMemory = 512,
                PersistenceEnabled = true,
            },
            Logger.None,
            LocalAddress.Resolve
        );

        var region = configuration.DataStorageConfiguration.DefaultDataRegionConfiguration;
        Assert.Equal(4096L * 1024 * 1024, region.MaxSize);
        Assert.True(region.MetricsEnabled);
        Assert.True(region.PersistenceEnabled);
        Assert.Equal(512, configuration.JvmInitialMemoryMb);
        Assert.Equal(512, configuration.JvmMaxMemoryMb);
    }

    [Fact]
    public void SpiPortAndClusterEndpoints_ConfigureDiscovery()
    {
        var configuration = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                SpiPort = 47600,
                ClusterEndpoints = ["10.0.0.1:47500", "10.0.0.2:47500",],
                ConsistentId = "node-1",
            },
            Logger.None,
            LocalAddress.Resolve
        );

        var spi = Assert.IsType<TcpDiscoverySpi>(configuration.DiscoverySpi);
        Assert.Equal(47600, spi.LocalPort);
        Assert.Equal(
            ["10.0.0.1:47500", "10.0.0.2:47500",],
            Assert.IsType<TcpDiscoveryStaticIpFinder>(spi.IpFinder).Endpoints
        );
        Assert.Equal("node-1", configuration.ConsistentId);
    }

    [Theory]
    [InlineData(null, 47500)]
    [InlineData(47600, 47600)]
    public void WithoutClusterEndpoints_TheNodeIsItsOwnStaticDiscoveryEndpoint(int? spiPort, int endpointPort)
    {
        var configuration = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                SpiPort = spiPort,
            },
            Logger.None,
            LocalAddress.Resolve
        );

        var spi = Assert.IsType<TcpDiscoverySpi>(configuration.DiscoverySpi);
        Assert.Equal(
            [$"{LocalAddress.Value}:{endpointPort}",],
            Assert.IsType<TcpDiscoveryStaticIpFinder>(spi.IpFinder).Endpoints
        );
    }

    [Fact]
    public void LocalAddress_IsResolvedOnlyWhenNeeded()
    {
        // a failing DNS lookup must not break the nodes that do not use the local address
        static string Fail()
        {
            throw new InvalidOperationException("Local IP Address Not Found!");
        }

        IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                ClusterEndpoints = ["a:47500",],
            },
            Logger.None,
            Fail
        );
        var withoutStaticIpFinder = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                UseTcpDiscoveryStaticIpFinder = false,
            },
            Logger.None,
            Fail
        );

        // the discovery of the Spring configuration (Kubernetes) stays
        Assert.Null(withoutStaticIpFinder.DiscoverySpi);
    }

    [Fact]
    public void PeerAssemblyLoading_IsOptIn()
    {
        var byDefault = IgniteConfigurationFactory.Create(
            new IgniteServerSettings(),
            Logger.None,
            LocalAddress.Resolve
        );
        var optedIn = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                PeerAssemblyLoading = true,
            },
            Logger.None,
            LocalAddress.Resolve
        );

        Assert.Equal(PeerAssemblyLoadingMode.Disabled, byDefault.PeerAssemblyLoadingMode);
        Assert.Equal(PeerAssemblyLoadingMode.CurrentAppDomain, optedIn.PeerAssemblyLoadingMode);
    }

    [Theory]
    [InlineData(false, null, DataPageEvictionMode.Random2Lru)]
    [InlineData(false, "RANDOM_LRU", DataPageEvictionMode.RandomLru)]
    // stored data cannot be read with Disabled: up to 2.18, the server wrote it with Random2Lru
    [InlineData(true, null, DataPageEvictionMode.Random2Lru)]
    [InlineData(true, "Disabled", DataPageEvictionMode.Random2Lru)]
    public void PageEviction_PersistentRegionsKeepTheLayoutOfStoredData(
        bool persistent,
        string? mode,
        DataPageEvictionMode expected
    )
    {
        var configuration = IgniteConfigurationFactory.Create(
            new IgniteServerSettings
            {
                EnableAuthentication = false,
                PersistenceEnabled = persistent,
                PageEvictionMode = mode,
            },
            Logger.None,
            LocalAddress.Resolve
        );

        Assert.Equal(expected, configuration.DataStorageConfiguration.DefaultDataRegionConfiguration.PageEvictionMode);
    }

    [Theory]
    // the expected options follow the options to split
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData(" -Xss1m   -Dfoo=bar ", "-Xss1m", "-Dfoo=bar")]
    [InlineData("\"-Dapp.name=my app\" -Xss1m", "-Dapp.name=my app", "-Xss1m")]
    [InlineData("-Dapp.name='my app' -Dq=\"it's\"", "-Dapp.name=my app", "-Dq=it's")]
    [InlineData("-Dempty=\"\"", "-Dempty=")]
    public void SplitJvmOptions_SplitsAtWhitespace_OutsideQuotes(string? options, params string[] expected) =>
        Assert.Equal(expected, IgniteConfigurationFactory.SplitJvmOptions(options));

    [Fact]
    public void SplitJvmOptions_WithAnUnclosedQuote_IsNull_AndAValidationError()
    {
        Assert.Null(IgniteConfigurationFactory.SplitJvmOptions("\"-Dapp.name=my app"));
        Assert.Contains(
            "EXTRA_JVM_OPTS has an unclosed quote.",
            new IgniteServerSettings
            {
                ExtraJvmOpts = "-Dapp.name='my app",
            }.Validate()
        );
    }

    [Theory]
    [InlineData("<igniteConfiguration />", false)]
    [InlineData("<igniteConfiguration><discoverySpi type='TcpDiscoverySpi' /></igniteConfiguration>", false)]
    [InlineData(
        "<igniteConfiguration><discoverySpi type='TcpDiscoverySpi'><ipFinder type='TcpDiscoveryStaticIpFinder'>" +
        "<endpoints><string>127.0.0.1:47500</string></endpoints></ipFinder></discoverySpi></igniteConfiguration>",
        true
    )]
    public void AConfigurationFileWithoutDiscovery_IsRefused_WhenNothingElseConfiguresIt(string xml, bool accepted)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, xml);
            IgniteServerSettings settings = new() { ConfigFile = file, UseTcpDiscoveryStaticIpFinder = false, };

            Assert.Empty(settings.Validate());
            var ex = Record.Exception(() => IgniteConfigurationFactory.Create(settings, Logger.None, () => "127.0.0.1"));

            if (accepted)
            {
                Assert.Null(ex);
            }
            else
            {
                Assert.Contains("CONFIG_FILE", Assert.IsType<InvalidOperationException>(ex).Message);
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    ///     With the default settings, the node is its own static endpoint: where a -ConfigFile binds it, and with a
    ///     warning when that replaces an ipFinder of the file.
    /// </summary>
    [Theory]
    [InlineData(
        "<igniteConfiguration><discoverySpi type='TcpDiscoverySpi' localPort='48500' /></igniteConfiguration>",
        LocalAddress.Value + ":48500",
        false
    )]
    [InlineData(
        "<igniteConfiguration><discoverySpi type='TcpDiscoverySpi' localAddress='127.0.0.1' /></igniteConfiguration>",
        "127.0.0.1:47500",
        false
    )]
    [InlineData("<igniteConfiguration localhost='127.0.0.1' />", "127.0.0.1:47500", false)]
    [InlineData("<igniteConfiguration localhost='0.0.0.0' />", LocalAddress.Value + ":47500", false)]
    [InlineData(
        "<igniteConfiguration><discoverySpi type='TcpDiscoverySpi'><ipFinder type='TcpDiscoveryStaticIpFinder'>" +
        "<endpoints><string>a:47500</string><string>b:47500</string></endpoints></ipFinder></discoverySpi>" +
        "</igniteConfiguration>",
        LocalAddress.Value + ":47500",
        true
    )]
    public void ConfigurationFile_Discovery_WithTheDefaultStaticDiscovery(string xml, string endpoint, bool warned)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, xml);
            CollectingSink logs = new();
            using var logger = logs.CreateLogger();

            var spi = Assert.IsType<TcpDiscoverySpi>(
                IgniteConfigurationFactory.Create(
                        new IgniteServerSettings
                        {
                            ConfigFile = file,
                        },
                        logger,
                        LocalAddress.Resolve
                    )
                    .DiscoverySpi
            );

            Assert.Equal([endpoint,], Assert.IsType<TcpDiscoveryStaticIpFinder>(spi.IpFinder).Endpoints);
            Assert.Equal(warned, logs.Logged("ipFinder"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("maxSize='4294967296' pageEvictionMode='Disabled'", true, true)]
    [InlineData("maxSize='2147483648' pageEvictionMode='Disabled'", false, true)]
    [InlineData("maxSize='2147483648' pageEvictionMode='Random2Lru'", false, false)]
    [InlineData("maxSize='2147483648'", false, false)]
    [InlineData("name='default'", false, false)]
    // stored data keeps its page layout, whatever the mode
    [InlineData("persistenceEnabled='true' pageEvictionMode='Disabled'", false, false)]
    public void ConfigurationFile_DataRegion_IsReplacedWithAWarning(
        string attributes,
        bool sizeWarned,
        bool modeWarned
    )
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(
                file,
                $"""
                 <igniteConfiguration xmlns="http://ignite.apache.org/schema/dotnet/IgniteConfigurationSection">
                   <dataStorageConfiguration>
                     <defaultDataRegionConfiguration {attributes} />
                   </dataStorageConfiguration>
                 </igniteConfiguration>
                 """
            );
            CollectingSink logs = new();
            using var logger = logs.CreateLogger();

            var region = IgniteConfigurationFactory.Create(
                    new IgniteServerSettings
                    {
                        ConfigFile = file,
                        EnableAuthentication = false,
                    },
                    logger,
                    LocalAddress.Resolve
                )
                .DataStorageConfiguration.DefaultDataRegionConfiguration;

            Assert.Equal(2048L * 1024 * 1024, region.MaxSize);
            Assert.Equal(DataPageEvictionMode.Random2Lru, region.PageEvictionMode);
            Assert.Equal(sizeWarned, logs.Logged("DEFAULT_OFF_HEAP_MEMORY"));
            Assert.Equal(modeWarned, logs.Logged("PAGE_EVICTION_MODE"));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void ExtraJvmOptions_CanTurnOffTheExitOnOutOfMemory() => Assert.Equal(
        ["-XX:+ExitOnOutOfMemoryError", "-XX:-ExitOnOutOfMemoryError",],
        IgniteConfigurationFactory.Create(
                new IgniteServerSettings
                {
                    EnableAuthentication = false,
                    ExtraJvmOpts = "-XX:-ExitOnOutOfMemoryError",
                },
                Logger.None,
                LocalAddress.Resolve
            )
            .JvmOptions.Where(option => option.Contains("ExitOnOutOfMemoryError", StringComparison.Ordinal))
    );
}
