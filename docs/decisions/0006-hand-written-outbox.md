# 6. A hand-written outbox, with MassTransit as the transport

## Context

Publishing to a broker and committing to a database cannot be made atomic. If
the message is published before the commit, a rollback leaves a message about
something that never happened. If it is published after, a crash in between
loses it. The outbox pattern stores the message in the same transaction as the
change and publishes it later.

MassTransit ships an Entity Framework outbox that does this.

## Decision

Messages are written to an `outbox_messages` table by the same `SaveChanges`
that writes the business change. `OutboxDispatcher`, a background service,
reads unpublished rows with `FOR UPDATE SKIP LOCKED`, publishes them through
MassTransit and marks them published after the broker confirms.

The outbox is written by hand, about 150 lines, instead of using MassTransit's:

- The service already owns its transaction in `IdempotentExecutor`. The outbox
  row has to join that exact transaction, which is one `Add` call here.
- The mechanism is the point of this repository. A table and a loop can be read
  and tested; a library switch cannot be explained in an interview.

MassTransit still does what it is good at: topology, serialization, consumer
retries, error queues, and swapping RabbitMQ for an in-memory transport in tests.

MassTransit is pinned to version 8, the last Apache-2.0 line. Version 9 requires
a commercial license.

## Consequences

- Delivery is at least once. A crash between publish and "mark published"
  publishes the row again. Consumers must be idempotent; the payout consumer is.
- Messages are published in id order per dispatcher, but with several instances
  running, global order is not guaranteed. Nothing here depends on order.
- Published rows are never deleted. A real deployment needs a cleanup job.
- In a production codebase without the teaching goal, MassTransit's built-in
  outbox would be the default choice.
