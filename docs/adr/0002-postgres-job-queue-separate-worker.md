# Jobs are queued in PostgreSQL and run by a separate Worker process

Processing Jobs are rows in PostgreSQL. A separate Worker host (its own project and container, sharing the database) polls for Pending Jobs and claims them with `SELECT ... FOR UPDATE SKIP LOCKED`, so several Worker instances never claim the same Job. FFmpeg saturates CPU for minutes at a time; running it in its own process keeps the API responsive and lets the two scale independently.

## Considered Options

- **BackgroundService inside the API process**: one less deployable, but FFmpeg load starves HTTP requests.
- **In-memory `Channel<T>`**: loses Jobs on restart, contradicting the requirement to persist Jobs.
- **A message broker (Azure Service Bus, RabbitMQ)**: rejected for v1. The Job row must exist in PostgreSQL anyway; a broker adds infrastructure and a dual-write problem for no throughput we need.

## Leases, Attempts and the time limit

A claim sets a lease (`Worker:LeaseDuration`, 5 minutes) that the Worker renews every third of its length while the Job runs. Any Worker, before it claims, takes back Processing Jobs whose lease has run out: to Pending while Attempts remain (`Worker:MaxAttempts`, 3), otherwise to Failed. A claim is identified by the Job's `AttemptCount`, so a Worker whose Job was taken back can neither renew the newer claim nor record a result over it (`Status` and `AttemptCount` are EF concurrency tokens). One Attempt may run for at most `Worker:MaxRunTime` (2 hours); then FFmpeg is killed and the Job Failed, not retried, since a second run would take as long.
