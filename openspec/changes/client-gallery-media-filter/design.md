# Design

## Context

The prototype renders local replica metadata and already uses TagSearch; missing originals are represented by a null URI or an error set. See proposal.md.

## Goals / Non-Goals

**Goals:** Apply an in-memory predicate to existing display entries and exercise it with synthetic metadata.

**Non-Goals:** Modify synchronization, first login, security or storage.

## Decisions

Use a labelled native select for keyboard accessibility and a shared pure predicate for testability. Exact MIME matches avoid classifying unknown types by filename; All keeps them visible. Keep tag matching delegated to TagSearch. A server-side query would add network coupling and is rejected.

## Risks / Trade-offs

Unknown media is visible only in All; this prevents unsupported types being misclassified. Offline UI launch depends on existing platform support; use isolated smoke where available and report gaps.
