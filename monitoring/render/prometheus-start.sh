#!/bin/sh
set -eu
: "${API_METRICS_HOST:?API_METRICS_HOST must be set}"
sed "s/__API_METRICS_HOST__/${API_METRICS_HOST}/g" /etc/prometheus/prometheus.yml.template > /tmp/prometheus.yml
exec /bin/prometheus --config.file=/tmp/prometheus.yml --storage.tsdb.path=/prometheus --storage.tsdb.retention.time=15d --web.listen-address=:9090
