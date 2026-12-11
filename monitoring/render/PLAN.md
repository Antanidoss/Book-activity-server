# Render monitoring implementation plan

1. Build on the deployed production revision; preserve local work and verify HTTP metrics are opt-in and only available on the dedicated listener.
2. Provision private Prometheus and authenticated Grafana in Frankfurt with persistent disks, a preconfigured datasource and dashboard. Keep production API credentials outside the repository.
3. Run both repositories' complete test suites and exercise the container images and private metrics endpoint. Review the Render Blueprint before applying it.
4. Deploy the API with a private metrics listener, provision monitoring, then verify the target, dashboard, and public endpoint isolation.
