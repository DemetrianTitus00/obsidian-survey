# Obsidian Survey — Design

**Date:** 2026-07-12
**Status:** Approved by Carole (sections reviewed incrementally during brainstorming);
hardened after adversarial review (backup/ops, document schema evolution, security,
GDPR, draft persistence)

## Purpose

A general-purpose survey engine. Survey authors define their own questions, answer
types, scoring rules, and profile semantics per survey. Respondents answer via the
browser; answers are scored into named dimensions; dimension scores map to labels;
the combination of labels is the respondent's profile. Authors extract individual
profile reports, aggregate analytics, and raw CSV exports.

## Confirmed requirements

- **Authoring:** visual builder UI (web). No config-file authoring in v1.
- **Answer types (v1):** single choice, multiple choice (checkbox), number
  (min/max bounds), regex-validated free text, scale/Likert (sugar for single choice).
- **Scoring model:** dimensions + thresholds. Each choice or number-range contributes
  points to one or more named dimensions. Per dimension, score ranges map to labels.
  The label combination is the profile.
  - v1 scoping call: regex-validated text answers are captured and validated but
    **unscored** (they appear in reports). Scoring free text is a later feature.
- **Respondent access, per survey:** open shareable link, or invitation-only with
  tracked identity (per-person tokenized URLs).
- **Result visibility:** respondents see their own dimension scores and assigned
  profile labels on the completion page **if the author enables it** (per-survey
  toggle). They never see the full report.
- **Reports:** individual profile report (HTML + PDF), aggregate analytics per
  survey, raw CSV export.
- **Tenancy:** single organization now; every aggregate root carries `TenantId`
  (one default tenant row) so multi-tenant SaaS later is a filter, not a rewrite.
- **Deployment:** local Docker on an existing workstation, exposed through
  Tailscale alongside another already-hosted app. Small scale; single instance.

## Stack (decided)

- **Backend:** .NET 10, ASP.NET Core, minimal API endpoints.
- **Frontend:** Blazor Web App — static SSR for respondent pages (fast, mobile
  browsers, PWA manifest), interactive server components for the builder.
- **Database:** PostgreSQL (Docker container), EF Core + Npgsql.
- **Orchestration:** .NET Aspire AppHost for local dev and docker-compose publish.

Considered alternatives: React SPA + API (better builder ecosystem, but a second
stack and no cheaper native path — React Native is a rewrite); Razor Pages + HTMX +
SQLite (smallest footprint, but fights builder interactivity and multi-tenancy).

### Multiplatform discipline

UI components live in a shared Razor Class Library and talk to the backend **only
through a typed `ISurveyApiClient`** — never EF or server services directly. This
keeps a future .NET MAUI Blazor Hybrid native client a small incremental project
(new shell + token auth) instead of a refactor. Phones are served today by the
responsive web UI + PWA.

## Solution layout

```
obsidian-survey/
├── ObsidianSurvey.AppHost/          # Aspire orchestration (app + Postgres)
├── ObsidianSurvey.ServiceDefaults/  # telemetry, health checks, resilience
├── ObsidianSurvey.Web/              # Blazor Web App: hosts UI + /api endpoints
├── ObsidianSurvey.UI/               # RCL: all UI components, use ISurveyApiClient
├── ObsidianSurvey.Domain/           # entities + scoring engine (pure, no I/O)
├── ObsidianSurvey.Infrastructure/   # EF Core, Npgsql, migrations, repositories
└── tests/
    ├── ObsidianSurvey.Domain.Tests/         # scoring engine, validators (xUnit)
    └── ObsidianSurvey.Integration.Tests/    # API + Testcontainers Postgres
```

One deployable web app. Exposure via Tailscale is a host concern (`tailscale serve`
on the compose-mapped port); not part of the application.

## Data model

Core principle: **survey definitions are immutable versioned documents; responses
are relational rows pinned to the version they answered.**

- **Tenant** — one default row today; `TenantId` on all aggregate roots, enforced
  with EF global query filters.
- **Survey** — tenant, name, status (`Draft` / `Published` / `Closed`), access mode
  (`OpenLink` / `InviteOnly`), `ShowResultsToRespondent` flag, open-link token
  (when in open-link mode), reference to current draft/published version.
- **SurveyVersion** — immutable JSONB snapshot created at each publish:
  - `schemaVersion`: integer discriminator inside the document. Every consumer
    (scoring engine, report renderer, aggregate dashboard) deserializes by schema
    version; old shapes remain readable forever. Any change to the document shape
    bumps the version and adds a reader, never a backfill of historical rows.
  - `questions[]`: **stable GUID id**, text, type, required flag, validation
    (regex pattern, number min/max), score contributions (per choice or per
    number-range: points into one or more dimensions, referenced **by dimension
    GUID**, never by name — renames can't orphan history).
  - `dimensions[]`: stable GUID id + display name.
  - `profileMappings[]`: per dimension (by GUID), ordered score ranges → labels.
    Choices and ranges also carry stable GUIDs.
  - Immutability is **DB-enforced**, not conventional: a Postgres trigger rejects
    `UPDATE`/`DELETE` on published `SurveyVersion` rows.
- **Response** — pinned to a `SurveyVersion`; answers (JSONB); respondent identity
  (from invitation; for open-link surveys, built-in name/email fields the author
  can toggle on as required or optional); started/
  submitted timestamps; computed dimension scores and profile labels stored at
  submit time (always recomputable from answers + pinned definition).
- **ResponseDraft** — autosaved in-progress answers, keyed by the respondent's
  token; written on every answer change, deleted on successful submit. Drafts are
  never scored; only submission requires scoring to succeed. This is what makes
  "never store an unscored response" survivable for a respondent on a flaky mobile
  connection — reopening the tokenized URL resumes from the draft.
- **Invitation** — per-survey name/email + single-use 128-bit token. Consumption
  is atomic at the DB level (unique constraint + transactional check-and-consume);
  a token is consumed by *submission*, not by opening the link, so an interrupted
  respondent can resume.
- **Authors/admins** — ASP.NET Identity, cookie auth.

Editing a published survey creates a new draft version; collected responses remain
valid against their original version.

## Flows

**Author:** sign in → create survey (draft) → builder: add questions, answer types,
per-choice dimension points, dimensions, threshold→label ranges → live validation
→ respondent-view preview → publish (snapshots version, activates access mode:
generates open link or opens invitation panel).

- **Builder autosave:** every edit persists the draft server-side immediately.
  Blazor Server holds UI state in a circuit that dies on disconnect (laptop sleep,
  Tailscale blip); autosave makes a dropped circuit cost seconds, not a session.
- **Publish blockers, not warnings:** the definition validators (dimension totals
  that can fall outside every mapped range, overlapping ranges, unreachable
  labels, questions contributing to undefined dimensions) **block publish** —
  an author cannot ship a survey that can produce an unmappable score.

**Respondent:** open tokenized URL → server validates token (survey published;
invitation not yet consumed) → single-page survey, server-rendered → answers
autosave to a `ResponseDraft` → client- and server-side validation → submit →
scoring engine runs → completion page (with own scores + profile labels if the
survey allows it). Interrupted respondents reopen the same URL and resume from
their draft.

## Scoring engine

Pure function in `Domain`, no I/O:

```
Score(definition, answers) → { dimensionScores, profileLabels }
```

**Combination rule (explicit):** a dimension's score is the **sum** of all
contributing points across all answered questions — every selected choice in a
multi-choice question contributes independently; number answers contribute the
points of the range they fall in; unanswered optional questions contribute zero.
No caps, no precedence, no per-question maximums in v1.

Deterministic; tested two ways:
- table-driven cases (every answer type, threshold boundary values, multi-
  dimension contributions), and
- **property-based tests** (FsCheck) asserting invariants over arbitrary valid
  definitions and answer sets: scoring is order-independent, every reachable
  dimension total maps to exactly one label (given publish-validated ranges),
  and recomputation of a stored response is byte-identical.

Stored results can be recomputed historically if a scoring bug is ever fixed.

## Reports

- **Individual:** HTML report page (respondent info, answers, per-dimension scores
  with ranges visualized, profile labels) + PDF download. v1 ships
  **print-optimized HTML** ("Save as PDF") — no licensing dependency, no deferred
  decision. QuestPDF (or similar) can replace it later behind the same report
  renderer if Acensi's situation fits its license; verify before adopting.
- **Aggregate:** per published survey — response count, completion rate, dimension
  score distributions, profile-label breakdown, per-question answer distributions;
  dashboard page with simple charts. When a survey has responses across multiple
  versions, the dashboard shows a **per-version breakdown** and flags the mix —
  never silently blends responses scored under different definitions.
- **Raw export:** streaming CSV — one row per response; columns: respondent
  identity, survey version, each question's answer, each dimension score, profile
  labels. Cells starting with `=`, `+`, `-`, `@`, tab, or CR are prefixed with `'`
  (OWASP CSV-injection guidance) — respondent free text is untrusted input.

## Security & error handling

- Builder and report routes require author auth (Identity cookies, lockout on
  repeated failures).
- Respondent tokens: unguessable (128-bit), single-purpose, validated server-side
  on every request; consumption is DB-atomic (see Invitation).
- **Untrusted free text:** respondent answers are HTML-encoded on every render
  path (reports, dashboards, builder previews) and formula-escaped on CSV export.
  Blazor's default encoding covers Razor output; the rule here is that no report
  or export path may ever emit raw answer text.
- **Open-link abuse:** per-IP rate limiting on submission endpoints
  (ASP.NET `RateLimiter` middleware) and a per-draft-token submission de-dupe.
  Open links are pollutable by design (anonymous), but not for free and not in bulk.
- Secrets: Postgres credentials via Aspire-managed parameters locally and a
  git-ignored `.env` consumed by docker-compose in deployment — never committed.
- API errors: RFC 7807 ProblemDetails; validation errors field-mapped for the UI.
- Response submission is atomic: answers + computed scores in one transaction; a
  scoring failure rejects the submission loudly — never store an unscored
  response. The respondent's draft survives a failed submission, so nothing is
  lost while the failure is investigated.

## Data protection (GDPR)

Responses contain personal data (names, emails, free-text answers); Acensi is a
French company, so this is CNIL territory from day one.

- **Retention:** each survey defines a retention period (default 24 months after
  closure); a background job purges expired responses, drafts, and invitations.
- **Erasure:** a per-respondent delete flow removes their response, draft, and
  invitation rows in one action (Article 17). Exported CSVs and downloaded PDFs
  leave the system's control at download time; the UI states this at export.
- **Processing location:** the hosting workstation is a named processing location;
  the Postgres volume lives on it. Encryption at rest is delegated to OS-level
  full-disk encryption (BitLocker) on that machine — verified at deployment, not
  assumed.
- **Access:** report and export access requires author auth; author actions on
  respondent data (view report, export, delete) are written to a simple audit log
  table.

## Testing

- xUnit table-driven + FsCheck property-based tests: scoring engine, definition
  validators (see Scoring engine section for the invariants).
- **Architecture test** (NetArchTest or equivalent): `ObsidianSurvey.UI` must not
  reference `ObsidianSurvey.Infrastructure` or EF Core — the `ISurveyApiClient`
  boundary is build-enforced, not a code-review convention.
- Integration tests: API against Testcontainers Postgres, including tenant-filter
  coverage (a second seeded tenant must be invisible through every query path) and
  atomic token consumption under concurrent requests.
- Playwright end-to-end paths: open-link happy path (create → respond → report
  shows correct profile), invite-only flow, validation-error flow, results-hidden-
  from-respondent flow, draft resume after interruption.
- All of the above run in CI on every push; merge is gated on green.

## Operations: backup, recovery, resilience

The workstation is a single point of failure holding the only copy of every
response ever collected. That is accepted for v1 — data loss is not.

- **Backup:** nightly `pg_dump` (cron/scheduled task on the host) to a second
  physical disk **and** an off-machine destination (NAS or cloud object storage
  via the host's Tailscale network). Restore is tested once at deployment, not
  assumed. Accepted RPO: 24 hours.
- **Restart policy:** all containers run `restart: unless-stopped`; the app
  container health-checks Postgres and retries on startup (Aspire service
  defaults), so an overnight Docker/OS update self-heals.
- **Resource limits:** compose sets CPU/memory limits on both containers so the
  co-hosted app and the survey stack cannot starve each other.
- **Alerting (minimal):** a scheduled host task pings the app's health endpoint
  and notifies on failure — an unreachable survey during a collection window
  should page a human, not wait to be noticed.

## Out of scope (v1)

- Config-file (JSON/YAML) survey authoring.
- Scoring of free-text answers.
- Multi-page/sectioned surveys.
- Native MAUI client and offline survey-taking.
- Multi-tenant onboarding/billing (model is tenant-ready only).
