# Client library (`AspNetCore.Ignite`)

`AspNetCore.Ignite` connects ASP.NET Core applications to an Apache Ignite 2 cluster as thin clients: dependency
injection, options, logging, a health check, and connections with retries.

The package targets .NET 10 (`net10.0`), like the server. Releases publish it to GitHub Packages, which needs a token
to install even a public package (a classic personal access token with `read:packages`), and to nuget.org once the
release workflow has its key (`NUGET_API_KEY`):

```
dotnet nuget add source https://nuget.pkg.github.com/dradoaica/index.json --name dradoaica \
  --username <user> --password <token> --store-password-in-clear-text
dotnet add package AspNetCore.Ignite
```

```csharp
services.AddIgnite();                                         // the ASPNETCORE_IGNITE_* settings below
services.AddIgnite(configuration.GetSection("Ignite"));       // or a section bound to IgniteClientOptions
services.AddIgnite(options => options.Cache.Backups = 2);     // and/or code
services.AddHealthChecks().AddIgnite();                       // healthy when the cluster is reachable and active
```

`IIgniteManager` connects on first use (with retries), not when the service is resolved; concurrent callers share one
connection attempt (`GetClientAsync` waits for it without blocking a thread, which the health check relies on, and no
thread waits between its retries; `Dispose` ends them). It creates and destroys caches (`GetOrCreateCacheClientAsync`,
`DestroyCacheAsync`) and gives the thin client (`GetClientAsync`) for SQL, compute, transactions, etc., without blocking
a thread while it connects. The blocking `GetOrCreateCacheClient` and `DestroyCache` are obsolete, and removed in the
next major version. The client logs through `Microsoft.Extensions.Logging` (category `Apache.Ignite`). For LINQ queries,
add the `Apache.Ignite.Linq` package.

Keep the cache that `GetOrCreateCacheClientAsync` returns, which threads can share, rather than asking for it on every
request: each call asks the server again, and the calling thread waits for the answer. In a test on one machine, that
made a read take 1.5 to 1.8 times as long.

Without dependency injection, `IgniteClientFactory` builds the thin client configuration from the same options
(`GetIgniteClientConfiguration`) and connects (`ConnectAsClient`, thin or [thick](#thick-clients)), and `CacheFactory`
creates caches with the defaults below.

The options (`IgniteClientOptions`), each with the flat setting (e.g., an environment variable) that also sets it, where
there is one. A true/false setting takes only `true` or `false` (in any case), or nothing; another value (e.g., `1`)
fails when the options are first read, with the setting named:

- `Endpoints` (setting `ASPNETCORE_IGNITE_ENDPOINT`, default `127.0.0.1`): Thin client endpoints (comma-separated).
  The endpoints of a configuration section replace those of the setting rather than being added to them. In a section,
  they are a list or one comma-separated value (e.g., `Ignite__Endpoints` in the environment); the single value replaces
  a list, whichever source each comes from.
  Ignite.NET looks host names up only once, when the client is created. If every address that the client knows changes
  (e.g., the container of a single node was replaced, or all pods at once), it does not find the cluster again until
  the application restarts. Name an address that stays: in Kubernetes, the Service with a cluster IP (the chart's
  `<release>-aspnetcore-ignite-server`) rather than the headless one or the pods.
- `UserName` / `Password` (setting `ASPNETCORE_IGNITE_USER_NAME` / `ASPNETCORE_IGNITE_PASSWORD`, default _(empty)_):
  Credentials.
- `UseSsl` (setting `ASPNETCORE_IGNITE_USE_SSL`, default `false`): Enables SSL (the OS chooses the protocol, TLS 1.3
  included).
- `SslCertificatePath` / `SslCertificatePassword` (setting `ASPNETCORE_IGNITE_SSL_CERTIFICATE_PATH` /
  `ASPNETCORE_IGNITE_SSL_CERTIFICATE_PASSWORD`, default _(empty)_): Client certificate.
- `SslSkipServerCertificateValidation` (setting `ASPNETCORE_IGNITE_SSL_SKIP_SERVER_CERTIFICATE_VALIDATION`, default
  `false`): Skips server certificate validation (insecure, testing only).
- `SslCheckCertificateRevocation` (setting `ASPNETCORE_IGNITE_SSL_CHECK_CERTIFICATE_REVOCATION`, default `true`): Checks
  the revocation of the server certificate. Set it to `false` for a certificate of a private CA that publishes no
  revocation list: the check fails then, and the connection with it, even where the machine trusts the CA.
- `EnableClusterDiscovery` (setting `ASPNETCORE_IGNITE_ENABLE_CLUSTER_DISCOVERY`, default `true`): Connects to the other
  server nodes too (partition awareness): turn it off when their addresses are not reachable. The client then sends no
  heartbeats either, as Ignite.NET would discover the nodes through them: it notices a connection that was dropped in
  silence (e.g., an idle one, by a load balancer) only at its next call, after `SocketTimeout` at worst.
- `RetryLimit`, `SocketTimeout` (default `5`, `30 s`): Thin client retries of read operations and socket timeout.
- `ConnectRetryCount`, `OperationRetryCount` (default `6`, `3`): Retries of connecting and, once connected, of
  transient failures (lost connection, cluster not active), after waits of 2, 4, 8 and 16 seconds, then of 30 seconds
  each. A connection that fails after its retries fails the operation at once. With the defaults, the first use of
  the obsolete blocking members (`GetOrCreateCacheClient`, `DestroyCache`) blocks its thread for up to about 90
  seconds while the cluster is unreachable: use `GetOrCreateCacheClientAsync` and `DestroyCacheAsync`.
- `Cache.Backups` (default `1`): Backups of created caches.
- `Cache.EnablePlatformCache` (default `false`): Keeps a deserialized copy of every entry in the .NET memory of the
  (.NET) server nodes: faster reads there, but roughly double the memory per entry. Only for caches created through a
  thick client or a server node (`CacheFactory.GetOrCreateCache`): a thin client cannot configure a platform cache, so
  `IIgniteManager` refuses to create a cache with it (`NotSupportedException`).
- `Cache.GroupByValueType` (default `true`): Puts the caches of the same value type into one cache group (shared
  partitions and storage), named after the type; a name over 227 bytes, as nested generic types have, becomes the short
  name and a hash. Ignite requires the same number of backups in the whole group, so a cache with another `Backups` than
  the existing ones of its value type is refused ("Backups mismatch for caches related to the same group"), also when
  another application created those: create it with `false`.

## Names and text

Persistent servers name files after caches and their groups. With names of at most 227 bytes (in UTF-8), without `/` and
without emoji, caches survive restarts and their snapshots can be restored. Otherwise:

- The library refuses (`ArgumentException`) names that do not work: a name that is too long for its directory, over 249
  bytes for a cache without a group and over 244 for a group, on which persistent servers halt, and an emoji in the name
  of a cache or group, on which they halt too or with which clients do not find the cache.
- A cache in a group whose name contains a `/` or has more than 237 bytes works, but servers cannot save its
  configuration: after a restart of the whole cluster, and in a restored snapshot, it is missing until an application
  creates it again, which brings its entries back.

Ignite.NET garbles text with characters outside the Basic Multilingual Plane, e.g., emoji: each of them adds two NUL
characters at the end, so `😀` is read back as `😀\0\0` (Ignite 2.18 and 2.19). Trim them after reading
(`TrimEnd('\0')`). .NET clients find the entries of such keys, and SQL finds such values as parameters, but not as
literals of the statement; other clients see the NUL characters.

## Thick clients

A thick client is a client node: `IgniteClientFactory.ConnectAsClient` with an `IgniteConfiguration` starts it, and a
JVM, in the application's process. The machine needs Java (the servers run Java 17), and the project a reference of its
own to the `Apache.Ignite` package, in the version that this package uses: only then does the build copy Ignite's jars
beside the application. Without them, the start fails with "Java class is not found".

The client joins the cluster through the discovery (47500) and communication (47100) ports, which the Helm chart's
NetworkPolicy admits from the release's pods only (see
[Kubernetes](https://github.com/dradoaica/AspNetCore.Ignite/blob/main/docs/kubernetes.md)). The servers refuse a node
whose authentication or shutdown policy is not theirs. Ignite.NET has no property for the policy, so it comes from a
Spring file:

```csharp
using var ignite = IgniteClientFactory.ConnectAsClient(new IgniteConfiguration
{
    AuthenticationEnabled = true, // as the servers: false with ENABLE_AUTHENTICATION=false
    SpringConfigUrl = Path.Combine(AppContext.BaseDirectory, "client-node.xml"),
    DiscoverySpi = new TcpDiscoverySpi
    {
        IpFinder = new TcpDiscoveryStaticIpFinder { Endpoints = ["ignite-0:47500"] }
    }
});
```

```xml
<!-- client-node.xml -->
<beans xmlns="http://www.springframework.org/schema/beans"
       xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
       xsi:schemaLocation="http://www.springframework.org/schema/beans
            http://www.springframework.org/schema/beans/spring-beans.xsd">
    <bean class="org.apache.ignite.configuration.IgniteConfiguration">
        <property name="shutdownPolicy" value="GRACEFUL"/>
    </bean>
</beans>
```
