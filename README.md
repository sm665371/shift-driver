# shift-driver

A single, cross-platform driver for automating the **Shift** browser across **all** its surfaces —
web pages, the web-UI shell (tabs, address bar, sidebar), and native chrome (right-click menus,
dialogs) — with one verb set that's easy for an LLM to drive.

It attaches to a **normally-launched, real Shift** at the OS level. No `--remote-debugging-port`, no
automation flags, no Playwright-spawned `about:blank` instance — so what you drive is the actual
shipping product, with real onboarding, profile, and UI.

## Why this design

Shift is a Chromium fork. Chromium projects **both** its native chrome and its web content into each
OS's platform accessibility tree — that's how screen readers (VoiceOver, NVDA) read a browser. So at
the OS accessibility layer the tree is **already unified**: one attach point, one tree, everything in
it. We don't build a hybrid or a tree-merger; we read the tree the browser already exposes.

That gives one façade over two native backends:

| Surface | Windows | macOS |
| --- | --- | --- |
| Accessibility API | UI Automation (via [FlaUI](https://github.com/FlaUI/FlaUI), in-process, `CacheRequest`-batched) | Accessibility API (`AXUIElement`, via P/Invoke) |
| Web page content | web AX document (stitched under the shell) | same |
| Web-UI shell (tabs, omnibox, sidebar) | web AX document | same |
| Native context menus / dialogs | Views → UIA | Views/Cocoa → AX |

> On Windows this is deliberately **not** WinAppDriver. WinAppDriver uses UIA too, but as a client
> *without* caching — it serializes the whole tree to XML per XPath query. FlaUI is the same UIA with
> `CacheRequest` batching and scoped child walks, in-process, no HTTP hop.

## Architecture

```
             ShiftDriver (façade)              ← same API on both OSes
                    │
             IShiftBackend
            ┌───────┴────────┐
   WindowsUiaBackend     MacAxBackend
      (FlaUI/UIA)        (AXUIElement)
```

- `src/Shift.Driver/` — core. Platform-agnostic façade + `SnapshotNode`/`ElementSpec`, plus the two
  backends under `Windows/` and `Mac/`. Multi-targets `net8.0` (macOS backend) and `net8.0-windows`
  (Windows backend); each backend compiles only into its matching target.
- `src/Shift.Driver.Mcp/` — a stdio MCP server exposing the verbs as tools, so an LLM/agent drives
  Shift with the same surface a test does.

## Verbs

`snapshot` → `click` / `right_click` / `type` / `read` / `wait_for`. The mental model is
**look → act by ref → look again**. A snapshot is a pruned, ref-tagged tree; you act on a node by its
`ref` (e.g. `e12`) and never touch the accessibility API directly.

Right-click is handled end-to-end: `right_click(ref)` fires the native context-menu action and waits
for the menu to appear — it shows up as nodes in the **same** tree, so you `snapshot` again and
`click` the item. No coordinate math, no second backend.

### As a library (C#)

```csharp
using Shift.Driver;

using var driver = ShiftDriver.Attach();     // finds the running Shift window/app
string tree = driver.Snapshot();             // JSON; or driver.SnapshotTree() for typed nodes
driver.Click("e12");
driver.Type("e34", "hello@shift.com");
driver.RightClick("e40");                     // opens native menu; snapshot again to see items
```

### As an MCP server

Point your agent/client at the built `Shift.Driver.Mcp` executable (stdio transport). Tools:
`shift_attach`, `shift_snapshot`, `shift_click`, `shift_right_click`, `shift_type`, `shift_read`,
`shift_wait_for`.

## Locator contract (important)

For web nodes, stable identifiers come from the **DOM**, and the web-ui team controls them:

| Snapshot field | Windows (UIA) | macOS (AX) | Source in web-ui |
| --- | --- | --- | --- |
| `id` | `AutomationId` | `AXIdentifier` | DOM `id` attribute |
| `name` | `Name` | `AXTitle`/`AXDescription` | `aria-label` / text / `aria-labelledby` |
| `role` | ControlType | AX role | element tag / ARIA role |

**`data-testid` does NOT surface to the accessibility layer** — only `id` and the accessible name do.
To make an element durably locatable, add a DOM `id` (→ `id`) or an `aria-label` (→ `name`) in
`web-ui`. That accessibility work doubles as the test contract.

> The Windows `id` mapping is verified against Shift's Chromium source. The macOS `AXIdentifier`
> mapping for web content should be confirmed once on-device — see "Status" below.

## Building

Windows-only backend requires Windows; macOS-only backend requires macOS. CI builds both
(`.github/workflows/build.yml`).

```bash
dotnet build -c Release                 # builds all applicable target frameworks
dotnet build -c Release -f net8.0       # macOS backend only
dotnet build -c Release -f net8.0-windows   # Windows backend only (on Windows)
```

**macOS** additionally requires the driving process to hold Accessibility (TCC) permission:
System Settings → Privacy & Security → Accessibility. Without it, `Attach` throws with a clear message.

## Status

Initial scaffold. **Not yet built or run on a real Shift** — treat backends as a starting structure:

- The `ModelContextProtocol` package is preview; pin/adjust the version on first restore.
- Verify on-device: (1) that a tab's page content nests under the shell node in one walk, (2) the
  macOS web `AXIdentifier` mapping, (3) snapshot size/latency on heavy pages (tune pruning in
  `ShiftDriverOptions`).
- Waits are condition-based polling (not fixed sleeps); tune intervals/timeouts via `ShiftDriverOptions`.
