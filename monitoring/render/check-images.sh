#!/usr/bin/env bash
set -euo pipefail

docker build -f monitoring/render/Dockerfile.prometheus -t book-activity-prometheus:ci .
docker build -f monitoring/render/Dockerfile.grafana -t book-activity-grafana:ci .

network=$(docker network create "book-activity-ci-$$")
cleanup() {
  if [[ -n ${grafana:-} ]]; then docker rm -f "$grafana" >/dev/null; fi
  if [[ -n ${prometheus:-} ]]; then docker rm -f "$prometheus" >/dev/null; fi
  docker network rm "$network" >/dev/null
}
trap cleanup EXIT

prometheus=$(docker run --rm -d --network "$network" --network-alias prometheus \
  -e API_METRICS_HOST=api book-activity-prometheus:ci)

export GF_SECURITY_ADMIN_PASSWORD
GF_SECURITY_ADMIN_PASSWORD=$(openssl rand -hex 24)
grafana=$(docker run --rm -d --network "$network" -p 127.0.0.1::3000 \
  -e GF_SECURITY_ADMIN_PASSWORD -e GF_AUTH_ANONYMOUS_ENABLED=false -e GF_USERS_ALLOW_SIGN_UP=false \
  -e PROMETHEUS_HOSTPORT=prometheus:9090 book-activity-grafana:ci)
url="http://$(docker port "$grafana" 3000/tcp)"
curl -fsS --retry 30 --retry-delay 1 --retry-all-errors "$url/api/health"
docker exec "$prometheus" /bin/promtool check config /tmp/prometheus.yml
dashboard="$url/api/dashboards/uid/book-activity"
test "$(curl -sS -o /dev/null -w '%{http_code}' "$dashboard")" = 401
curl -fsS -u "admin:$GF_SECURITY_ADMIN_PASSWORD" "$dashboard" >/dev/null
curl -fsS -u "admin:$GF_SECURITY_ADMIN_PASSWORD" "$url/api/datasources/uid/prometheus/health"
