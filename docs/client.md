# Client library (`AspNetCore.Ignite`)

`AspNetCore.Ignite` connects ASP.NET Core applications to an Apache Ignite 2 cluster as thin clients: dependency
injection, options, logging, a health check, and connections with retries.

The package targets .NET 10. Releases publish it to nuget.org once the release workflow has its key, and to GitHub
Packages, which needs a token to install even a public package (a classic personal access token with `read:packages`):

```
dotnet nuget add source https://nuget.pkg.github.com/dradoaica/index.json --name dradoaica \
  --username <user> --password <token> --store-password-in-clear-text
dotnet add package AspNetCore.Ignite
```

A complete application (`Program.cs`), for the node of the quick start; keep the password out of the code, e.g., in the
environment (`ASPNETCORE_IGNITE_PASSWORD`):

```csharp
using Apache.Ignite.Core.Client.Cache;
using AspNetCore.Ignite;
using AspNetCore.Ignite.Abstractions;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddIgnite(options =>
{
    options.Endpoints = ["localhost:10800"];
    options.UserName = "ignite";
});
builder.Services.AddHealthChecks().AddIgnite();

var app = builder.Build();
app.MapHealthChecks("/health");

// connects on the first request and keeps the cache for the later ones; after a failure, the next request tries again
var ignite = app.Services.GetRequiredService<IIgniteManager>();
ICacheClient<int, string>? names = null;
async Task<ICacheClient<int, string>> GetNamesAsync() =>
    names ??= await ignite.GetOrCreateCacheClientAsync<int, string>("names");

app.MapPut("/names/{id:int}/{name}", async (int id, string name) => await (await GetNamesAsync()).PutAsync(id, name));
app.MapGet("/names/{id:int}", async (int id) =>
    await (await GetNamesAsync()).TryGetAsync(id) is { Success: true } found
        ? Results.Ok(found.Value)
        : Results.NotFound());

app.Run();
```

The ways to configure it (`using AspNetCore.Ignite;`):

```csharp
services.AddIgnite();                                         // the ASPNETCORE_IGNITE_* settings below
services.AddIgnite(configuration.GetSection("Ignite"));       // or a section bound to IgniteClientOptions
services.AddIgnite(options => options.Cache.Backups = 2);     // and/or code
services.AddHealthChecks().AddIgnite();                       // healthy when the cluster is reachable and active
```

`IIgniteManager` connects on first use (with retries), not when the service is resolved; concurrent callers share one
connection attempt, and `Dispose` ends it. It creates and destroys caches (`GetOrCreateCacheClientAsync`,
`DestroyCacheAsync`) and gives the thin client (`GetClientAsync`) for SQL, compute, transactions, etc., without blocking
a thread while it connects. That client is the manager's own, and every cache uses it: do not dispose it. The blocking
`GetOrCreateCacheClient` and `DestroyCache` are obsolete, and will be removed in the next major version. The client logs
through `Microsoft.Extensions.Logging` (category `Apache.Ignite`). For LINQ queries, add the `Apache.Ignite.Linq`
package.

Keep the cache that `GetOrCreateCacheClientAsync` returns, which threads can share: each call asks the server again and
blocks the calling thread, which made a read take 1.5 to 1.8 times as long in a test.

For SQL, mark the properties of the value type with `[QuerySqlField]` (`Apache.Ignite.Core.Cache.Configuration`). The
table has the name of the type, in the schema of the cache's name, and Ignite reads unquoted names in upper case; `_key`
is the key:

```csharp
var people = await ignite.GetOrCreateCacheClientAsync<int, Person>("people");
await people.PutAsync(1, new Person { Name = "Ada", Age = 36 });
var query = new SqlFieldsQuery("SELECT _key, Name FROM Person WHERE Age > ?", 30); // Apache.Ignite.Core.Cache.Query
foreach (var row in people.Query(query))
{
    Console.WriteLine($"{row[0]}: {row[1]}");
}

public class Person
{
    [QuerySqlField] public string Name { get; set; } = "";
    [QuerySqlField(IsIndexed = true)] public int Age { get; set; }
}
```

Without dependency injection, `IgniteClientFactory` builds the thin client configuration from the same options
(`GetIgniteClientConfiguration`) and connects (`ConnectAsClient`, thin or [thick](#thick-clients)), and `CacheFactory`
creates caches with the defaults below.

## Options

`IgniteClientOptions`, each with the flat setting (e.g., an environment variable) that also sets it, where there is one.
A true/false setting takes only `true` or `false`, or nothing; another value (e.g., `1`) fails when the options are
first read:

- `Endpoints` (setting `ASPNETCORE_IGNITE_ENDPOINT`, default `127.0.0.1`): Thin client endpoints (comma-separated).
  Those of a configuration section replace those of the setting; there, they are a list or one comma-separated value
  (e.g., `Ignite__Endpoints` in the environment), which replaces a list.
  **Name an address that stays:** Ignite.NET looks host names up only once, so if every address the client knows changes
  (e.g., all pods at once), it does not find the cluster again until the application restarts. In Kubernetes, use the
  Service with a cluster IP (the chart's `<release>-aspnetcore-ignite-server`), not the headless one or the pods.
- `UserName` / `Password` (setting `ASPNETCORE_IGNITE_USER_NAME` / `ASPNETCORE_IGNITE_PASSWORD`, default _(empty)_):
  Credentials.
- `UseSsl` (setting `ASPNETCORE_IGNITE_USE_SSL`, default `false`): Enables SSL (the OS chooses the protocol, TLS 1.3
  included). Without it, the other `Ssl...` options have no effect, and the client logs a warning about them.
- `SslCertificatePath` / `SslCertificatePassword` (setting `ASPNETCORE_IGNITE_SSL_CERTIFICATE_PATH` /
  `ASPNETCORE_IGNITE_SSL_CERTIFICATE_PASSWORD`, default _(empty)_): Client certificate.
- `SslSkipServerCertificateValidation` (setting `ASPNETCORE_IGNITE_SSL_SKIP_SERVER_CERTIFICATE_VALIDATION`, default
  `false`): Skips server certificate validation (insecure, testing only).
- `SslCheckCertificateRevocation` (setting `ASPNETCORE_IGNITE_SSL_CHECK_CERTIFICATE_REVOCATION`, default `true`): Checks
  the revocation of the server certificate. Set it to `false` for a private CA that publishes no revocation list: the
  connection fails otherwise, even where the machine trusts the CA.
- `EnableClusterDiscovery` (setting `ASPNETCORE_IGNITE_ENABLE_CLUSTER_DISCOVERY`, default `true`): Connects to the other
  server nodes too (partition awareness): turn it off when their addresses are not reachable or, with TLS, not in the
  servers' certificates, as on Kubernetes, where these are the IP addresses of the pods. The client then sends no
  heartbeats either, so it notices a connection dropped in silence (e.g., an idle one, by a load balancer) only at its
  next call, after `SocketTimeout` at worst.
- `RetryLimit`, `SocketTimeout` (default `5`, `30 s`): Thin client retries of read operations (`0` for none) and socket
  timeout. In a configuration section, write the timeout as `00:00:30`: `30` means 30 days, `30 s` fails, and `00:00:00`
  waits without a limit.
- `ConnectRetryCount`, `OperationRetryCount` (default `6`, `3`): Retries of connecting (about 90 seconds in all) and,
  once connected, of transient failures (lost connection, cluster not active) of the calls of `IIgniteManager`, after
  waits of 2, 4, 8, 16, then 30 seconds. Once connecting has failed (at once with a wrong password), calls in the next 2
  seconds get the same error instead of connecting anew. Each wait is logged as a warning with its reason, so a wrong
  address shows at once. Lower `ConnectRetryCount`, or pass a `CancellationToken`, where a web request must not wait
  that long. The obsolete blocking members block their thread meanwhile. A write to a cache that fails (e.g., while its
  node restarts) is not retried, and may have been stored: retry it in your code.
- `Cache.Backups` (default `1`): Backups of created caches. A write returns once the primary copy has it, and nodes that
  fail in the next moment may lose it. For caches that must not, set `WriteSynchronizationMode` to `FullSync` in the
  `extendConfigurationAction` that creates them: writes then wait for the backups. Reads use the primary copy, so that
  they return the last write. `ReadFromBackup = true` there also allows backups, which can still have the previous value.
- `Cache.EnablePlatformCache` (default `false`): Keeps a deserialized copy of every entry in the .NET memory of the
  (.NET) server nodes: faster reads there, but roughly double the memory per entry. Only for caches created through a
  thick client or a server node (`CacheFactory.GetOrCreateCache`): `IIgniteManager`, a thin client, refuses to create a
  cache with it (`NotSupportedException`).
- `Cache.GroupByValueType` (default `true`): Puts the caches of the same value type into one cache group (shared
  partitions and storage), named after the type (a name over 227 bytes becomes the short name and a hash). Ignite
  requires the same number of backups in the whole group: create a cache with other `Backups` than the existing ones of
  its value type, also those of another application, with `false` ("Backups mismatch for caches related to the same
  group" otherwise).

## TLS errors

The messages of a failed TLS connection do not say what is wrong (on Linux):

| Message | Cause | Solution |
|---|---|---|
| The remote certificate was rejected by the provided RemoteCertificateValidationCallback | The host name (or IP address) in `Endpoints` is not in the server's certificate | Connect to a name in its `subjectAltName`, or renew it with that name |
| | The machine does not trust the CA of the certificate | Add the CA to the machine's trusted ones |
| | The CA publishes no revocation list, or it cannot be reached | `SslCheckCertificateRevocation=false` |
| "Failed to update topology information", with the first message | The client is connected, but the certificate does not name the addresses of the other nodes | `EnableClusterDiscovery=false`, or certificates with those addresses |
| Software caused connection abort (also after the retries) | The server uses TLS, and the client does not | `UseSsl=true` |
| | The server wants a client certificate (`SSL_CLIENT_AUTH`, its default) | `SslCertificatePath` and `SslCertificatePassword` |
| Received an unexpected EOF or 0 bytes from the transport stream | The client uses TLS, and the server does not | `USE_CLIENT_SSL=true` on the server |

`openssl s_client -connect <host>:10800 -CAfile ca.crt -verify_hostname <host> < /dev/null` names the first two causes
("Verify return code"). `SslSkipServerCertificateValidation` hides them, and lets anyone pose as the server.

## Names and text

Persistent servers name files after caches and their groups. With names of at most 227 bytes (in UTF-8), without `/` and
without emoji, caches survive restarts and their snapshots can be restored. Otherwise:

- The library refuses (`ArgumentException`) names on which persistent servers halt, or with which clients do not find
  the cache: an emoji in the name of a cache or group, and a name over 249 bytes for a cache without a group, or over
  244 for a group.
- A cache in a group whose name contains a `/` or has more than 237 bytes works, but is missing after a restart of the
  whole cluster, and in a restored snapshot, until an application creates it again, which brings its entries back.
- A cache without a group whose name has 233 to 249 bytes, or a group of 228 to 244 bytes, works, but its snapshots
  cannot be restored.

Ignite.NET garbles text with characters outside the Basic Multilingual Plane, e.g., emoji: each adds two NUL characters
at the end, so `😀` is read back as `😀\0\0` (Ignite 2.18 and 2.19). Trim them after reading (`TrimEnd('\0')`). .NET
clients find the entries of such keys, and SQL finds such values as parameters, but not as literals; other clients see
the NUL characters.

## Thick clients

A thick client is a client node: `IgniteClientFactory.ConnectAsClient` with an `IgniteConfiguration` starts it, and a
JVM, in the application's process. It needs:

- Java 17 on the machine, and a reference of the project's own to the `Apache.Ignite` package, in the version that this
  package uses: only then does the build copy Ignite's jars ("Java class is not found" otherwise);
- the discovery (47500) and communication (47100) ports, which the Helm chart's NetworkPolicy admits from the release's
  pods only (see [Kubernetes](https://github.com/dradoaica/AspNetCore.Ignite/blob/main/docs/kubernetes.md));
- the servers' authentication and shutdown policy: they refuse a node with others. Ignite.NET has no property for the
  policy, so it comes from a Spring file:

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
