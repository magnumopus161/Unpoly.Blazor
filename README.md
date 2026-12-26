# Unpoly.Blazor

Server-side adapter for [Unpoly 3](https://unpoly.com) on **Blazor static SSR**.

Unpoly requests full pages and extracts the target fragment on the client, which matches
how Blazor static SSR already renders. So this library is *not* a fragment-rendering
engine — it is a typed wrapper over the [server protocol](https://unpoly.com/up.protocol)
plus one component that skips rendering page chrome when only a fragment was asked for.

No Blazor internals are touched. No extra dependencies.

```
src/Unpoly.Blazor      the library (Razor Class Library)
sample/Jubin           e-commerce sample, static SSR — the lab
templates/             `dotnet new unpoly-blazor` — starter app, optional Tailwind
tests/                 17 unit tests + 72 browser tests (Playwright), one dotnet test
```

## Run

```bash
dotnet build
dotnet test                                      # 89 tests: 17 unit + 72 browser
dotnet run --project sample/Jubin
```

## Use

```csharp
// Program.cs
builder.Services.AddUnpoly(o => o.MainTargets = [".content"]);
// ...
app.UseUnpoly();        // before UseAntiforgery
app.UseAntiforgery();
```

```razor
@* App.razor — inside <head>, and drop blazor.web.js *@
<UnpolyHead />
```

```razor
@* MainLayout.razor — chrome is skipped on fragment requests *@
<UpChrome><NavMenu /></UpChrome>
<main class="content">@Body</main>
```

```razor
@* any page *@
@code {
    [CascadingParameter] public HttpContext Ctx { get; set; } = default!;
}
```

## Start a new app

```bash
dotnet new install Unpoly.Blazor.Templates
dotnet new unpoly-blazor -o My.App              # plain CSS
dotnet new unpoly-blazor -o My.App --tailwind   # Tailwind CSS v4 via npm
```

NuGet packages restore on creation. With `--tailwind`, `dotnet build` runs `npm install`
on the first build and regenerates `wwwroot/app.css` from `Styles/app.css` on every build,
so `dotnet run` stays the whole workflow. Source: [`templates/`](templates/).

## For AI agents using this library

[`.claude/skills/unpoly-blazor/`](.claude/skills/unpoly-blazor/) is a consumer-facing skill:
`SKILL.md` (setup, form contract, rules), `UX.md` (app-like behaviour), `PERFORMANCE.md`, `SERVER.md` (C# API), `ATTRIBUTES.md` (markup) and
`TROUBLESHOOTING.md`. Copy the whole folder into the consuming project:

```bash
mkdir -p .claude/skills/unpoly-blazor
for f in SKILL UX PERFORMANCE SERVER ATTRIBUTES TROUBLESHOOTING; do
  curl -o .claude/skills/unpoly-blazor/$f.md \
    https://raw.githubusercontent.com/magnumopus161/Unpoly.Blazor/main/.claude/skills/unpoly-blazor/$f.md
done
```

Claude Code picks it up automatically. Other agents read it as plain markdown - point their
`AGENTS.md` at `SKILL.md`. It is deliberately **not** an MCP server: this is static reference
text, and a server process would add installation and a runtime for nothing.

## Status

**All 7 phases complete · every documented concept demonstrated.**
Response headers set before a redirect are carried to the page redirected to.

- [`TASKS.md`](TASKS.md) — the phase-by-phase plan and what to do next
- [`VERIFY.md`](VERIFY.md) — the acceptance tests each phase must pass to count as done
- [`CONCEPTS.md`](CONCEPTS.md) — per-guide coverage: what is covered, what has nothing to cover
- [`AGENTS.md`](AGENTS.md) — working rules, locked decisions

## Why the project is shaped this way

It is a learning vehicle: each phase pairs a set of Unpoly guides with the methods and
sample feature that exercise them. Implementing ahead of the phase order defeats it —
see `AGENTS.md`.
