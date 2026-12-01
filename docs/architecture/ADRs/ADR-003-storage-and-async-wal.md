# ADR-003: Non-Blocking Async SQLite WAL & Provider-Agnostic Persistence

- **Status:** Accepted
- **Date:** 2026-12-01

## Context

Synchronous database queries on the 60 TPS game loop cause visible tick stalls during logins, ban checks, and Server-Side Character (SSC) saves.

## Decision

1. Configure SQLite with `PRAGMA journal_mode = WAL`, `synchronous = NORMAL`, `foreign_keys = ON`, and `busy_timeout = 5000`, allowing concurrent off-thread reads and serialized async write transactions.
2. Provide per-plugin isolated key-value/document storage (`IPluginStorage`) namespaced by `pluginId` so plugins cannot corrupt each other's schemas or core tables.
3. Version SSC snapshots transactionally with rolling backup retention and instant rollback.

## Consequences

- **Positive:** Zero main-thread disk I/O stalls; crash-safe atomic SSC writes; clean path to add a PostgreSQL provider behind the same repository contracts.
