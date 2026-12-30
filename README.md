# AspNetCore.IgniteServer (extracted from [Tarzan](https://github.com/awesomedotnetcore/Tarzan) and improved)

AspNetCore.IgniteServer runs an Apache Ignite 2 server node in a .NET process (Ignite.NET embedded mode), as a
container image for Docker and Kubernetes; each process runs one node. The server configures the node from environment
variables, activates its cluster, applies the `ignite` user's password, restarts the node when its certificates are
renewed, stops it gracefully, and serves health probes and Prometheus metrics.

Authentication is on by default, which makes the node persistent; TLS between nodes and for thin clients is available
but off by default (see the [Security Policy](SECURITY.md)). Nodes find each other through static endpoints or, in
Kubernetes, through the Kubernetes API.

The repository also contains `AspNetCore.Ignite`, a thin client library for ASP.NET Core applications (see
[Client library](docs/client.md)).

## When to use this

The database is Apache Ignite 2 itself: SQL, storage and clustering are the same. This project changes how a node is
run.

Use it to run Ignite 2 in containers without operating it by hand, above all in a .NET team:

* A cluster starts and scales out without manual steps: it activates itself, its baseline follows the topology, and lost
  partitions are reset (in memory, their data is gone).
* Rolling restarts wait for the data: a node stops once others hold copies of its partitions, and is ready again once it
  holds its own.
* Settings come from environment variables, and the invalid ones are all reported at startup.
* The server nodes are .NET processes, so platform caches work (created through a thick client or a server node).

Use something else when:

* you have Spring XML, automation or a Java team for Ignite already: Apache's own image (`apacheignite/ignite`) has one
  runtime and no extra layer, and the
  [ignite chart](https://github.com/dradoaica/helm-charts/tree/main/charts/ignite) runs it on Kubernetes;
* you need a new Ignite version on the day it is released: this project follows Ignite's releases;
* you want Ignite 3, which this project does not support;
* you only need a small in-memory cache: authentication, on by default, makes every node persistent, with
  [4 GB of disk for the WAL](docs/configuration.md#persistent-mode), and without it anyone who reaches the port has
  access.

## Quick start

```
docker run -d --name aspnetcore.ignite-server --restart unless-stopped \
  -p 10800:10800 -p 9464:9464 -v ignite-work:/app/work \
  -e IGNITE_USER_PASSWORD='<password>' ghcr.io/dradoaica/aspnetcore.ignite-server:2.19.0
curl http://localhost:9464/health/readiness
```

Give Docker about 5 GB of memory for the node: 1 GB of heap and 2 GB of data at the defaults, and what the JVM needs
([Configuring Memory](docs/configuration.md#configuring-memory) has the formula and the settings that lower it).

Thin clients connect to port 10800 (user `ignite`, the password above); `/metrics` on port 9464 serves Prometheus
metrics. The readiness probe answers `Healthy` once the node runs and holds its data, some seconds after the start; the
volume keeps that data across container restarts. For two nodes, see the
[Compose example](docs/configuration.md#examples).

## Documentation

* [Configuration](docs/configuration.md): command line options, settings, authentication, SSL and certificate rotation,
  health and metrics, the control utility, backup and restore, logging, network security, persistence and memory
* [Client library](docs/client.md): `AspNetCore.Ignite` for ASP.NET Core applications
* [Kubernetes](docs/kubernetes.md): deployment guidance, alerts and the
  [Helm chart](https://github.com/dradoaica/helm-charts/tree/main/charts/aspnetcore-ignite-server)
* [Architecture](docs/architecture.md): the components of the server and the client library, the node lifecycle,
  configuration and certificate rotation, with diagrams
* [Development](docs/development.md): Java modules, tests, building the image
* [Upgrading to 2.19.0](docs/upgrading.md)
* [Decisions](docs/adrs): the architectural decision records (ADRs) behind the design
* [Security Policy](SECURITY.md) and [Contributing](CONTRIBUTING.md)
