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

## Quick start

```
docker run -d --name aspnetcore.ignite-server -p 10800:10800 -p 9464:9464 -v ignite-work:/app/work \
  -e IGNITE_USER_PASSWORD='<password>' ghcr.io/dradoaica/aspnetcore.ignite-server:2.19.0
curl http://localhost:9464/health/readiness
```

Thin clients connect to port 10800 (user `ignite`, the password above); `/metrics` on port 9464 serves Prometheus
metrics. The readiness probe answers `Healthy` once the node runs and holds its data, some seconds after the start; the
volume keeps that data across container restarts.

## Documentation

* [Configuration](docs/configuration.md): command line options, settings, authentication, SSL and certificate rotation,
  health and metrics, the control utility and snapshots, logging, network security, persistence and memory
* [Client library](docs/client.md): `AspNetCore.Ignite` for ASP.NET Core applications
* [Kubernetes](docs/kubernetes.md): deployment guidance, alerts and the
  [Helm chart](https://github.com/dradoaica/helm-charts/tree/main/charts/aspnetcore-ignite-server)
* [Architecture](docs/architecture.md): the components of the server and the client library, the node lifecycle,
  configuration, certificate rotation and exit codes, with diagrams
* [Development](docs/development.md): Java modules, tests, building the image
* [Upgrading to 2.19.0](docs/upgrading.md)
* [Decisions](docs/adrs): the architectural decision records (ADRs) behind the design
* [Security Policy](SECURITY.md) and [Contributing](CONTRIBUTING.md)
