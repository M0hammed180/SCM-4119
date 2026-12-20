#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p logs
LOG=logs/pipeline-$(date +%Y%m%d-%H%M%S).log
exec > >(tee -a "$LOG") 2>&1
[ -f ~/.scm-secret ] && source ~/.scm-secret
: "${JWT_SECRET:?JWT_SECRET not set (source ~/.scm-secret or provide it from Jenkins)}"
export JWT_SECRET
VERSION=1.0.0
echo "== commit: $(git rev-parse --short HEAD 2>/dev/null || echo none)"

echo "== 1/5 build"
dotnet build SCM.slnx -c Release

echo "== 2/5 tests (local services)"
GRPC_PORT=5002 dotnet run --project ServiceB -c Release --no-build --no-launch-profile > /dev/null 2>&1 &
PB=$!
HTTP_PORT=5001 CAPACITY_GRPC_URL=http://localhost:5002 dotnet run --project ServiceA -c Release --no-build --no-launch-profile > /dev/null 2>&1 &
PA=$!
trap 'kill ${PA:-} ${PB:-} 2>/dev/null || true' EXIT
sleep 8
tools/run_tests.sh
kill $PA $PB 2>/dev/null || true
trap - EXIT

echo "== 3/5 build images"
docker build -f ServiceB/Dockerfile -t scm-4119-service-b:$VERSION .
docker build -f ServiceA/Dockerfile -t scm-4119-service-a:$VERSION .

echo "== 4/5 load images"
if kubectl config current-context | grep -q kind; then
  kind load docker-image scm-4119-service-a:$VERSION scm-4119-service-b:$VERSION
else
  echo "docker-desktop cluster uses local images, nothing to load"
fi

echo "== 5/5 deploy"
kubectl apply -f k8s/namespace.yaml
kubectl -n scm-4119 create secret generic scm-secrets --from-literal=JWT_SECRET=$JWT_SECRET --dry-run=client -o yaml | kubectl apply -f -
kubectl apply -f k8s/service-b.yaml -f k8s/service-a.yaml
kubectl -n scm-4119 rollout status deploy/service-b --timeout=180s
kubectl -n scm-4119 rollout status deploy/service-a --timeout=180s
kubectl -n scm-4119 get pods
echo "PIPELINE SUCCESS"
