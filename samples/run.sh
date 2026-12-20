#!/usr/bin/env bash
# Starts the infrastructure a demo needs, then runs the demo.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
ROOT="$(cd .. && pwd)"

usage() {
  cat <<USAGE
Usage: ./run.sh <demo>

  cqrs              Chatter.Samples.Cqrs, no infrastructure, Native AOT
  rabbitmq-scan     Chatter.Samples.RabbitMq, reflection scan, JIT
  rabbitmq-explicit Chatter.Samples.RabbitMq, explicit registration, JIT
  rabbitmq-aot      Chatter.Samples.RabbitMq.Aot, RabbitMQ, Native AOT
  asb-aot           Chatter.Samples.AzureServiceBus.Aot, Service Bus emulator, Native AOT
  sqlserver-aot     Chatter.Samples.SqlServer.Aot, Service Broker and change feed, Native AOT
  ef-aot            Chatter.Samples.EntityFramework.Aot, EF Core Outbox, Inbox, Unit of Work, purge, Native AOT
  down              stop all sample infrastructure
USAGE
}

wait_healthy() {
  echo "waiting for $1..."
  for _ in $(seq 1 40); do
    [ "$(docker inspect --format='{{.State.Health.Status}}' "samples-$1-1" 2>/dev/null)" = healthy ] && return 0
    sleep 3
  done
  echo "$1 did not become healthy in time" >&2
  exit 1
}

# Publishes a sample as Native AOT and runs the binary.
aot() {
  dotnet build "$ROOT/src/Chatter.SourceGenerators/src/Chatter.SourceGenerators" -c Release
  dotnet publish "$ROOT/samples/$1" -c Release -r linux-x64
  "$ROOT/samples/$1/bin/Release/net10.0/linux-x64/publish/$1"
}

rabbitmq() {
  docker compose up -d rabbitmq
  wait_healthy rabbitmq
}

# Starts SQL Server and runs sqlserver-init.sql, which provisions the Service Broker objects and tables.
sqlserver() {
  export ACCEPT_EULA=Y
  docker compose --profile sqlserver up -d --wait sqlserver
  docker compose --profile sqlserver run --rm sqlserver-init
}

case "${1:-}" in
  cqrs) aot Chatter.Samples.Cqrs ;;
  rabbitmq-scan) rabbitmq; dotnet run --project "$ROOT/samples/Chatter.Samples.RabbitMq" -- scan ;;
  rabbitmq-explicit) rabbitmq; dotnet run --project "$ROOT/samples/Chatter.Samples.RabbitMq" -- explicit ;;
  rabbitmq-aot) rabbitmq; aot Chatter.Samples.RabbitMq.Aot ;;
  asb-aot)
    ACCEPT_EULA=Y docker compose --profile asb up -d asb-sql asb-emulator
    echo "waiting for the Service Bus emulator..."
    until curl -sf http://localhost:5300/health >/dev/null; do sleep 3; done
    aot Chatter.Samples.AzureServiceBus.Aot
    ;;
  sqlserver-aot) sqlserver; aot Chatter.Samples.SqlServer.Aot ;;
  ef-aot) sqlserver; aot Chatter.Samples.EntityFramework.Aot ;;
  down) docker compose --profile '*' down ;;
  *) usage; exit 1 ;;
esac
