#!/usr/bin/env bash
# Installs the aspnetcore-ignite-server chart with a locally built server image as a two-node persistent cluster,
# waits for the chart's probes, runs `helm test` and checks the NetworkPolicy. CI runs it in kind; run it by hand
# against any cluster that has the image, e.g.:
#   docker build -t ghcr.io/dradoaica/aspnetcore.ignite-server:e2e .
#   # kind:      kind load docker-image ghcr.io/dradoaica/aspnetcore.ignite-server:e2e
#   # microk8s:  docker save ghcr.io/dradoaica/aspnetcore.ignite-server:e2e -o image.tar && microk8s images import image.tar
#   KUBE_CONTEXT=microk8s NAMESPACE=ignite-e2e scripts/test-chart.sh ../helm-charts/charts/aspnetcore-ignite-server
#
# Environment: KUBE_CONTEXT (default: the current context), NAMESPACE (default: default; created if missing),
# RELEASE (default: ignite), IMAGE_TAG (default: e2e), KEEP=1 to leave the release installed afterward.
set -euo pipefail

chart_dir="${1:?usage: test-chart.sh <chart-directory>}"
release="${RELEASE:-ignite}"
namespace="${NAMESPACE:-default}"
context=(${KUBE_CONTEXT:+--context "$KUBE_CONTEXT"})
helm_context=(${KUBE_CONTEXT:+--kube-context "$KUBE_CONTEXT"})
# this release only: the cleanup must not touch another one in the namespace
selector="app.kubernetes.io/name=aspnetcore-ignite-server,app.kubernetes.io/instance=$release"

diagnostics() {
  kubectl "${context[@]}" -n "$namespace" get pods,pvc,svc -o wide || true
  kubectl "${context[@]}" -n "$namespace" describe pods || true
  kubectl "${context[@]}" -n "$namespace" logs -l "$selector" --all-containers --tail=200 || true
}
on_exit() {
  local status=$?
  [[ $status -eq 0 ]] || diagnostics
  exit "$status"
}
trap on_exit EXIT

kubectl "${context[@]}" get namespace "$namespace" > /dev/null 2>&1 || kubectl "${context[@]}" create namespace "$namespace"

helm "${helm_context[@]}" -n "$namespace" install "$release" "$chart_dir" \
  --set image.tag="${IMAGE_TAG:-e2e}" --set image.pullPolicy=Never \
  --set replicaCount=2 --set env.ACTIVATION_MIN_SERVER_NODES=2 \
  --set authentication.igniteUserPassword=e2e-secret \
  --set resources.requests.cpu=500m --set resources.limits.cpu=1 \
  --set resources.requests.memory=3Gi --set resources.limits.memory=3Gi \
  --set memory.onHeapMB=512 --set memory.offHeapMB=256 --set memory.maxDirectMemorySizeMB=1024 \
  --set persistence.storageVolume.size=1Gi --set persistence.walVolume.size=1Gi \
  --wait --timeout 10m

helm "${helm_context[@]}" -n "$namespace" test "$release" --logs

# The chart's NetworkPolicy (needs a network plugin that enforces it, as kind's and MicroK8s's do): a pod that is not of
# the release reaches the management port of a node, but not its discovery and communication ports, through which it
# could join the cluster.
image="$(kubectl "${context[@]}" -n "$namespace" get pods -l "$selector" -o jsonpath='{.items[0].spec.containers[0].image}')"
node_ip="$(kubectl "${context[@]}" -n "$namespace" get pods -l "$selector" -o jsonpath='{.items[0].status.podIP}')"
# shellcheck disable=SC2016 # expanded in the pod
kubectl "${context[@]}" -n "$namespace" run "$release-outsider" --image="$image" --image-pull-policy=Never \
  --restart=Never --rm --attach --quiet --command -- bash -c '
    reaches() { timeout 5 bash -c "< /dev/tcp/$0/$1" 2> /dev/null; }
    # the policy may take a moment to know the new pod
    for _ in 1 2 3 4 5; do reaches 9464 && break; sleep 2; done
    reaches 9464 || { echo "A pod outside the release cannot reach port 9464."; exit 1; }
    for port in 47500 47100; do
      ! reaches "$port" || { echo "A pod outside the release reaches port $port."; exit 1; }
    done
    echo "A pod outside the release reaches port 9464, and neither 47500 nor 47100."' "$node_ip"

if [[ "${KEEP:-}" != 1 ]]; then
  # deactivated first, so that the two nodes do not wait for each other's partitions while they stop
  pod="$(kubectl "${context[@]}" -n "$namespace" get pods -l "$selector" -o name | head -n 1)"
  kubectl "${context[@]}" -n "$namespace" exec "$pod" -- control.sh --set-state INACTIVE --yes > /dev/null
  helm "${helm_context[@]}" -n "$namespace" uninstall "$release" --wait
  kubectl "${context[@]}" -n "$namespace" delete pvc -l "$selector" --ignore-not-found
fi
