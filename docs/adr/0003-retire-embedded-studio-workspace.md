# ADR 0003: Retire Embedded Studio Workspace in Console

## Status

Accepted (2026-12-12). Supersedes [ADR 0002](0002-realtime-studio-agent-workspace.md). Implements Platform ADR-0081.

## Context

ADR 0002 embedded `<honua-studio-app>` (from `honua-studio`) into `honua-console` alongside a host-managed browser chat workspace, BFF proxy routes, and Studio-specific JS/Razor/model/contract files. Platform ADR-0081 retires Studio and app-building MCP tools in favor of compile-gated SDK Skills for building applications, while retaining Console's server administration, data catalog, layer/service/style/map publishing, content publication lifecycle, forms, workflows, and operations roles.

## Decision

1. Remove the `honua-studio` asset dependency, `Studio:EmbedJsStudio` configuration flag, `Honua.Sdk.Studio` package reference, embedded Studio Razor/JS modules (`studio-*.mjs`, `StudioHome`, `ProcessesWorkspacePage`, `RetiredStudioBuilderPage`, `StudioIntentResolver`), and Studio BFF/chat relay plumbing from `honua-console`.
2. Sunset `/studio` and retired `/studio/*` routes cleanly via a static retirement notice pointing operators to Console Content & Publications (`/catalog`, `/operate/publishing`) for hosting and publishing maps and to Honua SDK Skills for custom application authoring.
3. Retain and strengthen Console's core operator and native authoring views: Home/Connections, Data & Imports, Services & Layer Publishing, Styles (`/operate/layers/:id/style` and `/studio/styles`), Content & Publications (`/api/v1/console/content`, `/api/v1/console/publications`, `/studio/report`), Forms (`/studio/form`, `/studio/automations`), Analysis/Workflows/Jobs (`/operate/geoprocessing`, `/studio/workflows/:draftId`), and Operations/Health.

## Consequences

- Eliminates the cross-repo asset pin on `honua-studio`, `Honua.Sdk.Studio` NuGet dependency, and embedded Studio browser/BFF plumbing in `honua-console`.
- Simplifies Console authentication and BFF boundaries (no browser agent credential split or signed model transcript gating for Studio).
- Keeps Console focused on operating, publishing, styling, and governing Honua Server resources.
