using AspNetCore.IgniteServer.Utils;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace AspNetCore.IgniteServer;

/// <summary>
///     The server settings, with their defaults: overridden by appsettings.json (empty as shipped), by environment
///     variables of the same name, and by the command line options.
/// </summary>
internal sealed partial class IgniteServerSettings
{
    private const string ClientConnectorConfigurationPlaceholder = "<!-- CLIENT_CONNECTOR_CONFIGURATION -->";
    private const string ConnectorConfigurationPlaceholder = "<!-- CONNECTOR_CONFIGURATION -->";
    private const string ExtraBeansPlaceholder = "<!-- EXTRA_BEANS -->";
    private const string ExtraPropertiesPlaceholder = "<!-- EXTRA_PROPERTIES -->";

    /// <summary>The thin client connector with USE_CLIENT_SSL: Ignite.NET's has no SSL properties.</summary>
    private const string ClientSslConnectorConfiguration =
        """
        <property name="clientConnectorConfiguration">
            <bean class="org.apache.ignite.configuration.ClientConnectorConfiguration">
                <property name="sslEnabled" value="true"/>
                <property name="useIgniteSslContextFactory" value="false"/>
                <property name="sslClientAuth" value="{{SSL_CLIENT_AUTH}}"/>
                <property name="sslContextFactory">
                    <bean class="org.apache.ignite.ssl.SslContextFactory">
                        <property name="keyAlgorithm" value="{{SSL_KEY_ALGORITHM}}"/>
                        <property name="keyStoreType" value="{{SSL_KEY_STORE_TYPE}}"/>
                        <property name="trustStoreType" value="{{SSL_TRUST_STORE_TYPE}}"/>
                        <property name="keyStoreFilePath" value="{{SSL_KEY_STORE_FILE_PATH}}"/>
                        <property name="keyStorePassword" value="{{SSL_KEY_STORE_PASSWORD}}"/>
                        <property name="trustStoreFilePath" value="{{SSL_TRUST_STORE_FILE_PATH}}"/>
                        <property name="trustStorePassword" value="{{SSL_TRUST_STORE_PASSWORD}}"/>
                        <property name="protocol" value="{{SSL_PROTOCOL}}"/>
                    </bean>
                </property>
            </bean>
        </property>
        """;

    /// <summary>The list settings (e.g., CLUSTER_ENDPOINTS), with their keys.</summary>
    private static readonly IReadOnlyList<(PropertyInfo Property, string Key)> ListSettings =
    [
        .. typeof(IgniteServerSettings).GetProperties()
            .Where(property => property.PropertyType == typeof(List<string>))
            .Select(property => (property,
                property.GetCustomAttribute<ConfigurationKeyNameAttribute>()?.Name ?? property.Name)
            ),
    ];

    private readonly List<string> bindingErrors = [];
    private readonly SortedSet<string> givenNames = new(StringComparer.Ordinal);

    [ConfigurationKeyName("CONFIG_FILE")]
    public string? ConfigFile { get; set; }

    [ConfigurationKeyName("SPI_PORT")]
    public int? SpiPort { get; set; }

    [ConfigurationKeyName("CLUSTER_ENDPOINTS")]
    public List<string> ClusterEndpoints { get; set; } = [];

    [ConfigurationKeyName("USE_TCP_DISCOVERY_STATIC_IP_FINDER")]
    public bool UseTcpDiscoveryStaticIpFinder { get; set; } = true;

    [ConfigurationKeyName("DEFAULT_CONSISTENT_ID")]
    public string? ConsistentId { get; set; }

    /// <summary>
    ///     A Spring XML file with beans (e.g., data sources) next to the IgniteConfiguration bean, as extraBeans of the
    ///     Ignite chart.
    /// </summary>
    [ConfigurationKeyName("SPRING_EXTRA_BEANS_FILE")]
    public string? SpringExtraBeansFile { get; set; }

    /// <summary>
    ///     A Spring XML file with &lt;property&gt; elements of the IgniteConfiguration bean, as the configuration
    ///     sections of the Ignite chart. Verified on a node: userAttributes, binaryConfiguration, cacheConfiguration,
    ///     executorConfiguration, sqlConfiguration (SQL_SCHEMAS and SQL_QUERY_HISTORY_SIZE apply on top),
    ///     transactionConfiguration and the collision, deployment, failover and load balancing SPIs. The .NET configuration
    ///     wins for encryptionSpi (use -ConfigFile), the communication and discovery SPIs, data storage, the client connector.
    /// </summary>
    [ConfigurationKeyName("SPRING_EXTRA_PROPERTIES_FILE")]
    public string? SpringExtraPropertiesFile { get; set; }

    /// <summary>
    ///     SQL schemas created on start (a list, or comma-separated): they replace the sqlSchemas of a sqlConfiguration
    ///     in a Spring fragment.
    /// </summary>
    [ConfigurationKeyName("SQL_SCHEMAS")]
    public List<string> SqlSchemas { get; set; } = [];

    /// <summary>
    ///     SQL queries each node keeps in SYS.SQL_QUERIES_HISTORY: none by default, because the node that applies a new
    ///     IGNITE_USER_PASSWORD would keep its ALTER USER statement there, password included, readable by every SQL user
    ///     until it restarts (docs/adrs/0019). Empty for Ignite's default (1000).
    /// </summary>
    [ConfigurationKeyName("SQL_QUERY_HISTORY_SIZE")]
    public int? SqlQueryHistorySize { get; set; } = 0;

    /// <summary>Java peer class loading (Zero Deployment): the Java counterpart of PEER_ASSEMBLY_LOADING.</summary>
    [ConfigurationKeyName("PEER_CLASS_LOADING_ENABLED")]
    public bool PeerClassLoadingEnabled { get; set; }

    [ConfigurationKeyName("PEER_ASSEMBLY_LOADING")]
    public bool PeerAssemblyLoading { get; set; }

    [ConfigurationKeyName("ENABLE_AUTHENTICATION")]
    public bool EnableAuthentication { get; set; } = true;

    [ConfigurationKeyName("IGNITE_USER_PASSWORD")]
    public string? IgniteUserPassword { get; set; }

    [ConfigurationKeyName("IGNITE_USER_PREVIOUS_PASSWORD")]
    public string? IgniteUserPreviousPassword { get; set; }

    [ConfigurationKeyName("K8S_NAMESPACE")]
    public string? K8sNamespace { get; set; }

    [ConfigurationKeyName("K8S_SERVICE_NAME")]
    public string? K8sServiceName { get; set; }

    [ConfigurationKeyName("ACTIVATION_MIN_SERVER_NODES")]
    public int ActivationMinServerNodes { get; set; } = 1;

    /// <summary>When not set, 300 with persistence (a restarted node returns with its data) and 30 without.</summary>
    [ConfigurationKeyName("BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS")]
    public int? BaselineAutoAdjustTimeoutInSeconds { get; set; }

    [ConfigurationKeyName("AUTO_RESET_LOST_PARTITIONS")]
    public bool AutoResetLostPartitions { get; set; } = true;

    /// <summary>
    ///     No discovery is configured from .NET (no static endpoints, not even this node's own, and no discovery port),
    ///     so the nodes find each other through the Kubernetes API, as the Spring configuration says.
    /// </summary>
    internal bool UsesKubernetesDiscovery =>
        ClusterEndpoints.Count == 0 && !UseTcpDiscoveryStaticIpFinder && SpiPort is null;

    /// <summary>The names of the settings that a source sets, for the log: a mistyped name is missing from them.</summary>
    internal IReadOnlyCollection<string> GivenNames => givenNames;

    /// <summary>
    ///     Binds the settings. The list settings (<see cref="ListSettings" />) are lists (CLUSTER_ENDPOINTS__0, ...) or
    ///     comma-separated values, taken from the source of the highest priority that sets them. An empty setting (e.g.,
    ///     <c>WAL_MODE=</c>) is not set: it keeps its default, or is null when it is an optional number. A value of the
    ///     wrong type (e.g., <c>USE_SSL=1</c>) is an error of <see cref="Validate" />.
    /// </summary>
    public static IgniteServerSettings Load(IConfigurationRoot configuration)
    {
        IgniteServerSettings settings = new();
        foreach (var property in typeof(IgniteServerSettings).GetProperties())
        {
            var key = property.GetCustomAttribute<ConfigurationKeyNameAttribute>()?.Name;
            if (key is null ||
                property.PropertyType == typeof(List<string>) ||
                configuration[key] is not { } value ||
                (value.Length == 0 && Nullable.GetUnderlyingType(property.PropertyType) is null))
            {
                continue;
            }

            settings.givenNames.Add(key);
            try
            {
                property.SetValue(settings, configuration.GetValue(property.PropertyType, key));
            }
            catch (InvalidOperationException ex)
            {
                settings.bindingErrors.Add(ex.Message);
            }
        }

        foreach (var (property, key) in ListSettings)
        {
            var list = GetList(configuration, key, settings.bindingErrors);
            property.SetValue(settings, list);
            if (list.Count > 0)
            {
                settings.givenNames.Add(key);
            }
        }

        return settings;
    }

    /// <summary>
    ///     The list from the highest-priority source that sets <paramref name="key" />, and from that source only. Plain
    ///     binding would merge the sources index by index instead: with CLUSTER_ENDPOINTS__0=x and CLUSTER_ENDPOINTS__1=y in
    ///     the environment, <c>-Cluster a</c> would give [a, y] rather than [a]. An empty list is not set: the next source
    ///     decides. One of separators only (e.g., <c>"$A,$B"</c> with both unset) is an error, as a node without the
    ///     endpoints it was meant to have would start a cluster of its own.
    /// </summary>
    private static List<string> GetList(IConfigurationRoot configuration, string key, List<string> errors)
    {
        foreach (var provider in configuration.Providers.Reverse())
        {
            var indexes = provider.GetChildKeys([], key)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(index => int.TryParse(index, out var number) ? number : int.MaxValue)
                .Select(index => $"{key}:{index}")
                .ToList();
            var values = (indexes.Count > 0 ? indexes : [key,])
                .Select(name => provider.TryGet(name, out var value) ? value : null)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToList();
            if (values.Count == 0)
            {
                continue;
            }

            var list = values.SelectMany(SplitList).ToList();
            if (list.Count == 0)
            {
                errors.Add($"{key} has separators only.");
            }

            return list;
        }

        return [];
    }

    /// <summary>Returns the configuration errors (empty when the settings are valid).</summary>
    public IReadOnlyList<string> Validate()
    {
        List<string> errors = [.. bindingErrors,];
        RequireReadableFile(errors, "CONFIG_FILE", ConfigFile);
        ValidateCluster(errors);
        ValidatePassword(errors);
        ValidateJvm(errors);
        ValidateStorage(errors);
        ValidateSsl(errors);
        ValidateManagement(errors);
        ValidateSpringConfig(errors);
        return errors;
    }

    private void ValidateCluster(List<string> errors)
    {
        // Ignite takes the first free port of 100 from this one on, none of them a privileged one.
        if (SpiPort is < 1024 or > 65435)
        {
            errors.Add("SPI_PORT (-SpiPort) must be from 1024 to 65435.");
        }

        if (ActivationMinServerNodes < 1)
        {
            errors.Add("ACTIVATION_MIN_SERVER_NODES must be at least 1.");
        }

        if (BaselineAutoAdjustTimeoutInSeconds < 0)
        {
            errors.Add("BASELINE_AUTO_ADJUST_TIMEOUT_IN_SECONDS must not be negative.");
        }

        if (SqlQueryHistorySize < 0)
        {
            errors.Add("SQL_QUERY_HISTORY_SIZE must not be negative.");
        }

        // A -ConfigFile may configure the discovery instead.
        if (UsesKubernetesDiscovery &&
            string.IsNullOrWhiteSpace(ConfigFile) &&
            (string.IsNullOrWhiteSpace(K8sNamespace) || string.IsNullOrWhiteSpace(K8sServiceName)))
        {
            errors.Add(
                "K8S_NAMESPACE and K8S_SERVICE_NAME must be set for Kubernetes discovery (without CLUSTER_ENDPOINTS " +
                "and with USE_TCP_DISCOVERY_STATIC_IP_FINDER=false)."
            );
        }

        // The discovery port is set from .NET, which replaces the discovery of the Spring configuration (Kubernetes)
        // with one that has no IP finder: Ignite would then fall back to multicast, which finds no other pods.
        if (SpiPort is not null &&
            ClusterEndpoints.Count == 0 &&
            !UseTcpDiscoveryStaticIpFinder &&
            string.IsNullOrWhiteSpace(ConfigFile))
        {
            errors.Add(
                "SPI_PORT (-SpiPort) needs CLUSTER_ENDPOINTS or USE_TCP_DISCOVERY_STATIC_IP_FINDER=true: Kubernetes " +
                "discovery uses the default discovery port."
            );
        }
    }

    /// <summary>
    ///     Ignite.NET adds NUL characters to a text with a surrogate pair (e.g., an emoji). Ignite then refuses the ALTER
    ///     USER statement and logs it, password included (docs/adrs/0010).
    /// </summary>
    private void ValidatePassword(List<string> errors)
    {
        if (IgniteUserPassword?.Any(char.IsSurrogate) == true)
        {
            errors.Add(
                "IGNITE_USER_PASSWORD must not contain an emoji or another character beyond U+FFFF: Ignite.NET " +
                "garbles it, so it could not be applied."
            );
        }
    }

    private void ValidateSpringConfig(List<string> errors)
    {
        RequireReadableFile(errors, "SPRING_EXTRA_BEANS_FILE", SpringExtraBeansFile);
        RequireReadableFile(errors, "SPRING_EXTRA_PROPERTIES_FILE", SpringExtraPropertiesFile);

        // Spring evaluates "#{...}" (SpEL) in the values inserted into its configuration. The SSL values are inserted
        // only with USE_CLIENT_SSL, because USE_SSL alone configures the node from .NET.
        foreach (var (key, value) in ToSpringConfigPlaceholders())
        {
            var inserted = UseClientSsl || !key.StartsWith("SSL_", StringComparison.Ordinal);
            if (inserted && value?.Contains("#{", StringComparison.Ordinal) == true)
            {
                errors.Add($"{key} must not contain '#{{' (Spring would evaluate it as an expression).");
            }
        }
    }

    /// <summary>
    ///     How long the baseline waits for a stable topology before following it; when not set, 5 minutes with
    ///     persistence (a restarted node returns with its data, which is then not moved away and back) and 30 seconds without.
    /// </summary>
    public TimeSpan GetBaselineAutoAdjustTimeout(bool persistenceEnabled) =>
        TimeSpan.FromSeconds(BaselineAutoAdjustTimeoutInSeconds ?? (persistenceEnabled ? 300 : 30));

    /// <summary>Values for the placeholders of the Spring configuration and of its client SSL connector.</summary>
    public IReadOnlyDictionary<string, string?> ToSpringConfigPlaceholders() => new Dictionary<string, string?>
    {
        ["K8S_NAMESPACE"] = K8sNamespace,
        ["K8S_SERVICE_NAME"] = K8sServiceName,
        ["SSL_PROTOCOL"] = SslProtocol,
        ["SSL_KEY_STORE_FILE_PATH"] = SslKeyStoreFilePath,
        ["SSL_KEY_STORE_PASSWORD"] = SslKeyStorePassword,
        ["SSL_TRUST_STORE_FILE_PATH"] = SslTrustStoreFilePath,
        ["SSL_TRUST_STORE_PASSWORD"] = SslTrustStorePassword,
        ["SSL_KEY_STORE_TYPE"] = SslKeyStoreType,
        ["SSL_TRUST_STORE_TYPE"] = SslTrustStoreType,
        ["SSL_KEY_ALGORITHM"] = SslKeyAlgorithm,
        ["SSL_CLIENT_AUTH"] = SslClientAuth ? "true" : "false",
    };

    /// <summary>XML elements inserted verbatim (not escaped) at the placeholders of the Spring configuration.</summary>
    public IReadOnlyDictionary<string, string?> ToSpringConfigXmlPlaceholders() => new Dictionary<string, string?>
    {
        // rendered here, because what is inserted into the template is not searched for placeholders
        [ClientConnectorConfigurationPlaceholder] = UseClientSsl
            ? SpringConfigRenderer.Render(ClientSslConnectorConfiguration, ToSpringConfigPlaceholders()) : null,
        // Without a connector configuration, Ignite starts neither the REST API (Jetty) nor the TCP binary protocol.
        [ConnectorConfigurationPlaceholder] =
            RestEnabled ? null : "<property name=\"connectorConfiguration\"><null/></property>",
        [ExtraBeansPlaceholder] = ReadFile(SpringExtraBeansFile),
        [ExtraPropertiesPlaceholder] = (PeerClassLoadingEnabled
                                           ? "<property name=\"peerClassLoadingEnabled\" value=\"true\"/>\n" : "") +
                                       ReadFile(SpringExtraPropertiesFile),
    };

    private static List<string> SplitList(string? value) =>
        [.. (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),];

    private static string ReadFile(string? path) => string.IsNullOrWhiteSpace(path) ? "" : File.ReadAllText(path);

    /// <summary>
    ///     The enum value of that name, in either naming style (LogOnly or LOG_ONLY); null when there is none. Only names
    ///     count: Enum.TryParse also takes numbers and lists, and reads <c>LogOnly,Background</c> as None (no WAL).
    /// </summary>
    internal static T? ParseEnum<T>(string value)
        where T : struct, Enum
    {
        var name = value.Replace("_", string.Empty, StringComparison.Ordinal).Trim();
        return Enum.GetNames<T>().Contains(name, StringComparer.OrdinalIgnoreCase) ? Enum.Parse<T>(name, true) : null;
    }

    /// <summary>The enum value of a setting that <see cref="Validate" /> accepts; throws for one it reports.</summary>
    internal static T ParseValidEnum<T>(string key, string value)
        where T : struct, Enum =>
        ParseEnum<T>(value) ?? throw new InvalidOperationException($"{key} '{value}' is not valid (see Validate).");

    private static void RequirePositive(List<string> errors, string key, int? value)
    {
        if (value <= 0)
        {
            errors.Add($"{key} must be positive.");
        }
    }

    // Opened too: Ignite and .NET fail on a file without permission with errors that name neither it nor the setting.
    private static void RequireReadableFile(List<string> errors, string key, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        // the full path, because a relative one starts at the directory of the server, not at the caller's
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(path))
        {
            errors.Add($"{key} ({fullPath}) does not exist.");
            return;
        }

        try
        {
            using var file = File.OpenRead(path);
        }
        catch (UnauthorizedAccessException)
        {
            errors.Add(
                $"{key} ({fullPath}) cannot be read: the user that runs the server (1001 in the image) needs " +
                "permission."
            );
        }
        catch (IOException ex)
        {
            errors.Add($"{key} ({fullPath}) cannot be read: {ex.Message}");
        }
    }
}
