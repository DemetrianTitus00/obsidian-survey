# Obsidian Survey — Design

**Date:** 2026-07-12
**Status:** Approved by Carole (sections reviewed incrementally during brainstorming)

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
  - `questions[]`: text, type, required flag, validation (regex pattern, number
    min/max), score contributions (per choice or per number-range: points into one
    or more dimensions).
  - `dimensions[]`: named scoring axes.
  - `profileMappings[]`: per dimension, ordered score ranges → labels.
- **Response** — pinned to a `SurveyVersion`; answers (JSONB); respondent identity
  (from invitation; for open-link surveys, built-in name/email fields the author
  can toggle on as required or optional); started/
  submitted timestamps; computed dimension scores and profile labels stored at
  submit time (always recomputable from answers + pinned definition).
- **Invitation** — per-survey name/email + single-use 128-bit token.
- **Authors/admins** — ASP.NET Identity, cookie auth.

Editing a published survey creates a new draft version; collected responses remain
valid against their original version.

## Flows

**Author:** sign in → create survey (draft) → builder: add questions, answer types,
per-choice dimension points, dimensions, threshold→label ranges → live validation
(gaps: dimension totals that can fall outside every mapped range, overlapping
ranges, unreachable labels) → respondent-view preview → publish (snapshots version,
activates access mode: generates open link or opens invitation panel).

**Respondent:** open tokenized URL → server validates token (invitation unused,
survey published) → single-page survey, server-rendered → client- and server-side
validation → submit → scoring engine runs → completion page (with own scores +
profile labels if the survey allows it).

## Scoring engine

Pure function in `Domain`, no I/O:

```
Score(definition, answers) → { dimensionScores, profileLabels }
```

Deterministic; exhaustively table-driven-tested (every answer type, threshold
boundary values, unanswered optional questions contribute zero, multi-dimension
contributions). Stored results can be recomputed historically if a scoring bug is
ever fixed.

## Reports

- **Individual:** HTML report page (respondent info, answers, per-dimension scores
  with ranges visualized, profile labels) + PDF download. PDF via QuestPDF if its
  community license fits; otherwise print-optimized HTML ("Save as PDF"). Decided
  at implementation time; isolated behind the report renderer.
- **Aggregate:** per published survey — response count, completion rate, dimension
  score distributions, profile-label breakdown, per-question answer distributions;
  dashboard page with simple charts.
- **Raw export:** streaming CSV — one row per response; columns: respondent
  identity, each question's answer, each dimension score, profile labels.

## Security & error handling

- Builder and report routes require author auth (Identity cookies).
- Respondent tokens: unguessable (128-bit), single-purpose, validated server-side
  on every request.
- API errors: RFC 7807 ProblemDetails; validation errors field-mapped for the UI.
- Response submission is atomic: answers + computed scores in one transaction; a
  scoring failure rejects the submission loudly — never store an unscored response.

## Testing

- xUnit table-driven tests: scoring engine, definition validators.
- Integration tests: API against Testcontainers Postgres.
- One Playwright end-to-end smoke: author creates survey → respondent completes →
  report shows the correct profile.

## Out of scope (v1)

- Config-file (JSON/YAML) survey authoring.
- Scoring of free-text answers.
- Multi-page/sectioned surveys.
- Native MAUI client and offline survey-taking.
- Multi-tenant onboarding/billing (model is tenant-ready only).
