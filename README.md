# PPA settlement

A multi-tenant corporate-PPA settlement service: it allocates a solar plant's half-hourly output across a buyer's
sites, prices it, adds Japanese consumption tax and issues immutable invoices. A simplified learning model built from
public sources, with synthetic data; not a production billing system.

Status: in progress. The domain rules are in `SPEC.md`, approved; the code follows.

## How it is built

AI agents (Claude Code) write the code and the documents from the owner's decisions. The owner sets the rules and
approves `SPEC.md`; independent agent reviews judge each change before it merges (`CONTRIBUTING.md`).

## Dates

| Milestone | Date |
|---|---|
| `SPEC.md` approved | 2026-12-11 |
| Live URL first works | not yet |
