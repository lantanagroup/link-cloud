# Liveness probe for the Kafka listener services

Optional: nothing breaks without it, and no configuration change is needed.

Audit, Census, DataAcquisition, DataAcquisition.AcquisitionWorker, Normalization, QueryDispatch, Report and
Submission now serve `/health/live`. It returns 503 when one of the service's Kafka listeners has stopped, or has
spent longer than `KafkaListenerHealth:MaxBusyTime` (an ISO 8601 duration, default `PT10M`) on one message. A
database or Kafka outage does not fail it.

To have Kubernetes restart a stuck service, add this liveness probe to the container of each of those eight
deployments, on the port the container serves HTTP on (8080 in the standard images):

```yaml
livenessProbe:
  httpGet:
    path: /health/live
    port: 8080
  initialDelaySeconds: 60
  periodSeconds: 30
  timeoutSeconds: 5
  failureThreshold: 3
```

Point the probe at `/health/live`, never at `/health`. `/health` also checks the database and Kafka, so a probe on it
would restart every service during an outage of either.

`/health` now includes the listener check as well, so a stuck or failed listener also makes `/health` return 503.
