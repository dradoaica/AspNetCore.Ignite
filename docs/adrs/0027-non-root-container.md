---
id: ADR-0027
status: Proposed
date: 2026-11-30
decides: "runtime user and file-system permissions of the server image"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Run the server image as a non-root user with only the work directory writable

## Context and Problem Statement

The image runs as user 1001; only `/app/work` is writable by it (and by group 0, for arbitrary user
ids), and the application stays read-only (`Dockerfile:44-49`). The chart adds a read-only root file system, dropped
capabilities and a `RuntimeDefault` seccomp profile, with `emptyDir` volumes at `/tmp` and the data volumes mounted.

This record documents a decision the code already embodies (existing-system map, D27); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Non-root, writable work directory only
* Root user

## Decision Outcome

Chosen option: "Non-root, writable work directory only", because a compromised node then cannot modify
the application or the system, and the image runs under restricted Kubernetes security policies.

### Consequences

* Good, because works with read-only root file systems and arbitrary user ids
* Bad, because writable paths must be planned: the rendered Spring file and the control utility need `/tmp` (or `/dev/shm`, `src/AspNetCore.IgniteServer/control.sh:15-23`)

### Confirmation

The integration tests run the image as built; the SSL tests write the stores as user 1001.

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D27)
- `Dockerfile` (runtime stage)
- `src/AspNetCore.IgniteServer/control.sh`
